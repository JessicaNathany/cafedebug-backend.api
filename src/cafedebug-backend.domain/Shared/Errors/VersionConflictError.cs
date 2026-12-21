using cafedebug_backend.domain.Errors;

namespace cafedebug_backend.domain.Shared.Errors;

public sealed class VersionConflictError(string code, string message, long currentVersion) : Error(code, message)
{
    public long CurrentVersion { get; } = currentVersion;
}
