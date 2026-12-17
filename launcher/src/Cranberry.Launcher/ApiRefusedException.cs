using System.Net;

namespace Cranberry.Launcher;

/// <summary>The server answered with an error status. Still an InvalidOperationException for the
/// existing handlers; the status lets callers tell a refusal (401) from a busy server.</summary>
internal sealed class ApiRefusedException(string message, HttpStatusCode status) : InvalidOperationException(message)
{
    public HttpStatusCode Status { get; } = status;
}
