namespace LabArchive.Core;

/// <summary>
/// A failure a person can act on. Messages are Chinese and are shown verbatim by the UI,
/// mirroring the wording of the macOS build.
/// </summary>
public sealed class ReadIssueException : Exception
{
    public ReadIssueException(string message) : base(message) { }
}
