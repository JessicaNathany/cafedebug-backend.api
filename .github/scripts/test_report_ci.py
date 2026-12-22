"""Regression cases for the reports used by Build & Test."""

import io
import json
import runpy
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path


report = runpy.run_path(str(Path(__file__).with_name('report-ci.py')))


class ReportTests(unittest.TestCase):
    def setUp(self):
        root = tempfile.TemporaryDirectory()
        self.addCleanup(root.cleanup)
        self.root = Path(root.name)
        self.summary = io.StringIO()
        self.errors = []

    def write_trx(self, suite, *outcomes):
        path = self.root / suite / 'test-results.trx'
        path.parent.mkdir(exist_ok=True)
        root = ET.Element('TestRun')
        results = ET.SubElement(root, 'Results')
        for outcome in outcomes:
            ET.SubElement(results, 'UnitTestResult', outcome=outcome)
        summary = ET.SubElement(root, 'ResultSummary', outcome='Failed' if 'Failed' in outcomes else 'Completed')
        ET.SubElement(summary, 'Counters', total=str(len(outcomes)), passed=str(outcomes.count('Passed')),
                      executed=str(len(outcomes) - outcomes.count('NotExecuted')))
        ET.ElementTree(root).write(path)
        return path

    def test_failed_fast_suite_and_skipped_mysql_are_reported(self):
        self.write_trx('fast', 'Passed', 'Failed')
        self.write_trx('integration', 'Passed', 'NotExecuted')

        report['summarize_tests'](self.summary, self.root, {'fast': 'failure', 'integration': 'success'}, True, self.errors)

        self.assertIn('| Fast | failure | 2 | 1 | 1 | 0 |', self.summary.getvalue())
        self.assertIn('| MySQL integration | success | 1 | 1 | 0 | 1 |', self.summary.getvalue())
        self.assertEqual(self.errors, ['Fast did not complete successfully.', 'MySQL integration tests must run with zero skips.'])

    def test_zero_executed_and_malformed_trx_fail_the_report(self):
        self.write_trx('fast')
        self.write_trx('integration', 'Passed').write_text('<broken')

        report['summarize_tests'](self.summary, self.root, dict.fromkeys(('fast', 'integration'), 'success'), True, self.errors)

        self.assertEqual(self.errors, ['Fast reported zero executed tests.', 'MySQL integration TRX is missing or malformed.'])

    def test_failed_run_with_no_failed_test_rows_is_rejected(self):
        path = self.write_trx('fast', 'Passed')
        tree = ET.parse(path)
        tree.getroot().find('ResultSummary').set('outcome', 'Failed')
        tree.write(path)

        with self.assertRaises(ValueError):
            report['read_test_results'](path)

    def test_missing_and_malformed_coverage_do_not_produce_combined_percentage(self):
        attachment = self.root / 'fast' / 'attachment'
        attachment.mkdir(parents=True)
        (attachment / 'coverage.cobertura.xml').write_text('<coverage />')

        report['summarize_coverage'](self.summary, self.root, True, {'Fixture'}, self.errors)

        self.assertIn('| Combined | Incomplete | Incomplete |', self.summary.getvalue())
        self.assertEqual(self.errors, ['Fast coverage is missing or malformed.', 'MySQL integration coverage is missing or malformed.'])

    def write_coverage(self, suite, first, second):
        source = self.root / 'Fixture.cs'
        source.write_text('bool Pick(bool choice) => choice ? true : false;\n')
        attachment = self.root / suite / 'attachment'
        attachment.mkdir(parents=True)
        (attachment / 'coverage.cobertura.xml').write_text(
            '<coverage lines-covered="1" lines-valid="1" branches-covered="1" branches-valid="2">'
            '<packages><package name="Fixture"/></packages></coverage>')
        (attachment / 'coverage.opencover.xml').write_text(f'''
<CoverageSession>
  <Modules>
    <Module hash="fixture">
      <ModuleName>Fixture</ModuleName>
      <Files><File uid="1" fullPath="{source.as_posix()}"/></Files>
      <Classes><Class><FullName>Fixture</FullName><Methods>
        <Method cyclomaticComplexity="2" sequenceCoverage="100" branchCoverage="50">
          <Name>System.Boolean Fixture::Pick(System.Boolean)</Name>
          <FileRef uid="1"/>
          <SequencePoints>
            <SequencePoint vc="1" uspid="1" ordinal="0" sl="1" sc="1" el="1" ec="50" bec="2" bev="1" fileid="1"/>
          </SequencePoints>
          <BranchPoints>
            <BranchPoint vc="{first}" ordinal="0" path="0" offset="1" offsetend="2" sl="1" fileid="1"/>
            <BranchPoint vc="{second}" ordinal="1" path="1" offset="1" offsetend="3" sl="1" fileid="1"/>
          </BranchPoints>
        </Method>
      </Methods></Class></Classes>
    </Module>
  </Modules>
</CoverageSession>''')
        return attachment

    def test_combined_coverage_counts_shared_line_once_and_keeps_both_branch_hits(self):
        self.write_coverage('fast', 1, 0)
        self.write_coverage('integration', 0, 1)

        report['summarize_coverage'](self.summary, self.root, True, {'Fixture'}, self.errors)

        self.assertFalse(self.errors)
        self.assertIn('| Fast | 1/1 (100.00%) | 1/2 (50.00%) |', self.summary.getvalue())
        self.assertIn('| MySQL integration | 1/1 (100.00%) | 1/2 (50.00%) |', self.summary.getvalue())
        self.assertIn('| Combined | 1/1 (100.00%) | 2/2 (100.00%) |', self.summary.getvalue())
        self.assertTrue((self.root / 'merged' / 'index.html').is_file())

    def test_coverage_requires_every_production_assembly_in_both_formats(self):
        attachment = self.write_coverage('fast', 1, 0)
        expected = {'Fixture', 'MissingAssembly'}
        with self.assertRaises(ValueError):
            report['read_coverage'](attachment / 'coverage.cobertura.xml', expected)
        with self.assertRaises(ValueError):
            report['read_opencover'](attachment / 'coverage.opencover.xml', expected)

    def test_different_branch_points_do_not_produce_combined_percentage(self):
        self.write_coverage('fast', 1, 0)
        path = self.write_coverage('integration', 0, 1) / 'coverage.opencover.xml'
        tree = ET.parse(path)
        tree.find('.//BranchPoint').set('offsetend', '12')
        tree.write(path)

        report['summarize_coverage'](self.summary, self.root, True, {'Fixture'}, self.errors)

        self.assertEqual(self.errors, ['The suites reported different production coverage points.'])
        self.assertIn('| Combined | Incomplete | Incomplete |', self.summary.getvalue())
        self.assertFalse((self.root / 'merged' / 'index.html').exists())

    def test_empty_sarif_results_count_as_zero_and_warnings_are_reported(self):
        solution = self.root / 'projects.sln'
        solution.write_text('Project("{id}") = "Zero", "test\\Zero.csproj", "{id}"\n'
                            'Project("{id}") = "Warning", "src\\Warning.csproj", "{id}"\n')
        warning = {'level': 'warning', 'ruleId': 'CS1030'}
        suppressed = {'level': 'warning', 'ruleId': 'CS8618', 'suppressions': [{'kind': 'inSource'}]}
        for project, results in [('Zero', []), ('Warning', [warning, suppressed])]:
            job = self.root / 'code-quality' / project / 'net10.0'
            job.mkdir(parents=True)
            (job / 'diagnostics.sarif').write_text(json.dumps({'version': '2.1.0', 'runs': [{'results': results}]}))

        report['summarize_quality'](self.summary, self.root, solution, True, self.errors)

        self.assertIn('Analyzed 2 project(s), 0 error, 1 warning', self.summary.getvalue())
        self.assertIn('| warning | `CS1030` | 1 |', self.summary.getvalue())
        self.assertNotIn('CS8618', self.summary.getvalue())
        self.assertFalse(self.errors)

    def test_missing_project_sarif_and_malformed_sarif_are_rejected(self):
        solution = self.root / 'projects.sln'
        solution.write_text('Project("{id}") = "App", "src\\App.csproj", "{id}"\n')
        output = self.root / 'code-quality' / 'App' / 'net10.0'
        output.mkdir(parents=True)
        (output / 'diagnostics.sarif').write_text('{}')

        report['summarize_quality'](self.summary, self.root, solution, True, self.errors)

        self.assertEqual(self.errors, ['Malformed SARIF for `App`.', 'SARIF is missing for one or more solution projects.'])

    def test_sarif_runs_and_results_must_be_arrays(self):
        path = self.root / 'diagnostics.sarif'
        for runs in ({}, [{'results': {}}], [{'results': ''}]):
            with self.subTest(runs=runs):
                path.write_text(json.dumps({'version': '2.1.0', 'runs': runs}))
                with self.assertRaises(ValueError):
                    report['read_sarif'](path)


if __name__ == '__main__':
    unittest.main()
