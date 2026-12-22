"""Summarize and validate this workflow's test, coverage, and compiler artifacts."""

import collections
import json
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path, PurePosixPath


SUITES = {'fast': 'Fast', 'integration': 'MySQL integration'}
REPORTS = Path('TestResults')
SOLUTION = Path('cafedebug-backend.api.sln')


def read_test_results(path):
    root = ET.parse(path).getroot()
    outcomes = collections.Counter(row.attrib['outcome'] for row in root.findall('./{*}Results/{*}UnitTestResult'))
    passed = outcomes['Passed']
    skipped = outcomes['NotExecuted']
    total = sum(outcomes.values())
    failed = total - passed - skipped
    run_summary = root.find('./{*}ResultSummary')
    if run_summary is None or (not failed and run_summary.get('outcome') not in {'Completed', 'Passed'}):
        raise ValueError('TRX run did not complete successfully')
    counters = run_summary.find('./{*}Counters')
    if counters is None or any(int(counters.attrib[key]) != expected for key, expected in (
        ('total', total), ('passed', passed), ('executed', passed + failed),
    )):
        raise ValueError('TRX counts disagree')
    return passed, failed, skipped


def read_coverage(path, expected_modules=None):
    document = ET.parse(path).getroot()
    if document.tag != 'coverage':
        raise ValueError('expected Cobertura coverage')
    if expected_modules is not None:
        modules = [package.attrib['name'] for package in document.findall('./packages/package')]
        validate_modules(modules, expected_modules)
    ratios = []
    for metric in ('lines', 'branches'):
        hits = int(document.attrib[f'{metric}-covered'])
        total = int(document.attrib[f'{metric}-valid'])
        if not 0 <= hits <= total or (metric == 'lines' and not total):
            raise ValueError('invalid coverage counters')
        ratios.append(f'{hits}/{total} ({hits / total:.2%})' if total else 'N/A')
    return ratios


def validate_modules(modules, expected):
    if not expected or len(modules) != len(expected) or set(modules) != expected:
        raise ValueError('coverage assembly set differs from the production projects')


def read_opencover(path, expected_modules):
    root = ET.parse(path).getroot()
    if root.tag != 'CoverageSession':
        raise ValueError('expected OpenCover sequence points')
    modules = root.findall('./Modules/Module')
    validate_modules([module.findtext('ModuleName') for module in modules], expected_modules)
    inventory = collections.Counter()
    point_fields = {
        './SequencePoints/SequencePoint': ('sl', 'sc', 'el', 'ec'),
        './BranchPoints/BranchPoint': ('sl', 'path', 'offset', 'offsetend'),
    }
    for module in modules:
        if module.find('.//SequencePoint') is None:
            raise ValueError('production assembly has no sequence points')
        files = {file.attrib['uid']: file.attrib['fullPath'] for file in module.findall('./Files/File')}
        for method in module.findall('./Classes/Class/Methods/Method'):
            for kind, fields in point_fields.items():
                for point in method.findall(kind):
                    identity = (module.findtext('ModuleName'), method.findtext('Name'),
                                files[point.attrib['fileid']], kind, *(point.attrib[key] for key in fields))
                    inventory[identity] += 1
    return inventory


def read_sarif(path):
    log = json.loads(path.read_text(encoding='utf-8-sig'))
    runs = log.get('runs')
    if log.get('version') != '2.1.0' or not isinstance(runs, list) or not runs:
        raise ValueError('expected SARIF 2.1.0 runs')
    findings = collections.Counter()
    for run in runs:
        results = run.get('results')
        if not isinstance(results, list):
            raise ValueError('expected SARIF results array')
        for finding in results:
            if any(suppression.get('status', 'accepted') == 'accepted'
                   for suppression in finding.get('suppressions', [])):
                continue
            level = finding.get('level', 'warning')
            rule = finding['ruleId']
            if level not in {'error', 'warning', 'note', 'none'} or not re.fullmatch(r'[A-Za-z0-9_.-]{1,80}', rule):
                raise ValueError('invalid SARIF diagnostic')
            findings[level, rule] += 1
    return findings


def single_file(directory, pattern):
    paths = sorted(directory.glob(pattern))
    if len(paths) != 1:
        raise ValueError('expected exactly one report')
    return paths[0]


def render_coverage(inputs, output, html=False):
    formats = 'Cobertura;Html' if html else 'Cobertura'
    result = subprocess.run([
        'dotnet', 'reportgenerator',
        '-reports:' + ';'.join(map(str, inputs)),
        f'-targetdir:{output}',
        f'-reporttypes:{formats}',
        '-verbosity:Error',
    ], check=True, capture_output=True, text=True)
    if result.stdout.strip() or result.stderr.strip():
        raise ValueError('ReportGenerator could not process every input')
    if html and not (output / 'index.html').is_file():
        raise ValueError('missing HTML coverage')
    return read_coverage(output / 'Cobertura.xml')


def summarize_tests(summary, reports, statuses, build_succeeded, errors):
    summary.write('## Test results\n\n| Suite | Step | Executed | Passed | Failed | Skipped |\n| --- | --- | ---: | ---: | ---: | ---: |\n')
    for suite, label in SUITES.items():
        status = statuses[suite]
        try:
            passed, failed, skipped = read_test_results(reports / suite / 'test-results.trx')
        except (OSError, ET.ParseError, ValueError, KeyError):
            summary.write(f'| {label} | {status} | — | — | — | — |\n')
            if build_succeeded:
                errors.append(f'{label} TRX is missing or malformed.')
            continue
        executed = passed + failed
        summary.write(f'| {label} | {status} | {executed} | {passed} | {failed} | {skipped} |\n')
        if not executed:
            errors.append(f'{label} reported zero executed tests.')
        if failed or status != 'success':
            errors.append(f'{label} did not complete successfully.')
        if suite == 'integration' and skipped:
            errors.append('MySQL integration tests must run with zero skips.')


def summarize_coverage(summary, reports, build_succeeded, expected_modules, errors):
    summary.write('\n## Production coverage\n\n| Suite | Lines | Branches |\n| --- | ---: | ---: |\n')
    inputs = {}
    inventories = {}
    for suite, label in SUITES.items():
        try:
            read_coverage(single_file(reports / suite, '*/coverage.cobertura.xml'), expected_modules)
            opencover = single_file(reports / suite, '*/coverage.opencover.xml')
            inventories[suite] = read_opencover(opencover, expected_modules)
            inputs[suite] = opencover
        except (OSError, ET.ParseError, ValueError, KeyError):
            if build_succeeded:
                errors.append(f'{label} coverage is missing or malformed.')

    tool_ready = False
    if inputs:
        try:
            subprocess.run(['dotnet', 'tool', 'restore'], check=True)
            tool_ready = True
        except (OSError, subprocess.CalledProcessError):
            errors.append('Unable to restore the coverage reporting tool.')

    normalized = []
    for suite, label in SUITES.items():
        lines = branches = 'Unavailable'
        if tool_ready and suite in inputs:
            try:
                lines, branches = render_coverage([inputs[suite]], reports / suite / 'normalized')
                normalized.append(inputs[suite])
            except (OSError, ET.ParseError, ValueError, KeyError, subprocess.CalledProcessError):
                errors.append(f'Unable to generate {label.lower()} coverage reports.')
        summary.write(f'| {label} | {lines} | {branches} |\n')

    lines = branches = 'Incomplete'
    if len(normalized) == len(SUITES):
        if inventories['fast'] != inventories['integration']:
            errors.append('The suites reported different production coverage points.')
        else:
            try:
                lines, branches = render_coverage(normalized, reports / 'merged', html=True)
            except (OSError, ET.ParseError, ValueError, KeyError, subprocess.CalledProcessError):
                errors.append('Unable to generate combined coverage reports.')
    summary.write(f'| Combined | {lines} | {branches} |\n')


def solution_projects(solution):
    paths = re.findall(r'^Project\(.+?\) = "[^"]+", "([^"\n]+\.csproj)",',
                       solution.read_text(encoding='utf-8-sig'), re.MULTILINE)
    return {PurePosixPath(path.replace('\\', '/')) for path in paths}


def summarize_quality(summary, reports, solution, build_succeeded, errors):
    summary.write('\n## .NET code quality\n\n')
    expected = {project.stem for project in solution_projects(solution)}
    findings = collections.Counter()
    analyzed = set()
    paths = sorted((reports / 'code-quality').glob('*/*/diagnostics.sarif'))
    for path in paths:
        project = path.parent.parent.name
        try:
            findings.update(read_sarif(path))
            analyzed.add(project)
        except (OSError, ValueError, KeyError, TypeError, AttributeError):
            errors.append(f'Malformed SARIF for `{project}`.')
    missing = expected - analyzed
    if build_succeeded and (missing or not expected):
        errors.append('SARIF is missing for one or more solution projects.')
    if missing:
        summary.write('Unavailable project logs: ' + ', '.join(f'`{project}`' for project in sorted(missing)) + '.\n\n')
    if not analyzed:
        summary.write('No compiler or analyzer results were available.\n')
        return

    severity_totals = collections.Counter()
    for (level, _), count in findings.items():
        severity_totals[level] += count
    severity_counts = ', '.join(f'{severity_totals[level]} {level}' for level in ('error', 'warning', 'note', 'none'))
    summary.write(f'Analyzed {len(analyzed)} project(s), {severity_counts}.\n')
    if findings:
        summary.write('\n| Severity | Rule | Count |\n| --- | --- | ---: |\n')
        for (level, rule), count in findings.most_common(30):
            summary.write(f'| {level} | `{rule}` | {count} |\n')
        if len(findings) > 30:
            summary.write('\nSee the SARIF artifact for the remaining rules.\n')


def main():
    statuses = {suite: os.environ[f'{suite.upper()}_OUTCOME'] for suite in SUITES}
    build_succeeded = os.environ['BUILD_OUTCOME'] == 'success'
    expected_modules = {project.stem for project in solution_projects(SOLUTION) if project.parts[0] == 'src'}
    errors = []
    with open(os.environ['GITHUB_STEP_SUMMARY'], 'a', encoding='utf-8') as summary:
        summarize_tests(summary, REPORTS, statuses, build_succeeded, errors)
        summarize_coverage(summary, REPORTS, build_succeeded, expected_modules, errors)
        summarize_quality(summary, REPORTS, SOLUTION, build_succeeded, errors)
        if errors:
            summary.write('\n### Report errors\n\n' + ''.join(f'- {error}\n' for error in errors))
    for error in errors:
        print(error, file=sys.stderr)
    return bool(errors)


if __name__ == '__main__':
    sys.exit(main())
