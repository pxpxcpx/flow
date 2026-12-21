using Flow.Shared.Infrastructures;

namespace Flow.Shared.Exceptions;

public class ValueAssignmentException : Exception
{
    public readonly int ScriptId;

    public readonly int Step;

    public readonly Wrapper? Detail;

    public ValueAssignmentException()
    {
    }

    public ValueAssignmentException(string message, int scriptId = 0, int step = 0, Wrapper? detail = null)
        : base(message)
    {
        ScriptId = scriptId;
        Step = step;
        Detail = detail;
    }
}