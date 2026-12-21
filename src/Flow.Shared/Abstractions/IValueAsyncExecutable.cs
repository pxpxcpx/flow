namespace Flow.Shared.Abstractions;

/// <summary>
/// Defines the interface for an asynchronously executable object that using <see cref="ValueTask"/>.
/// </summary>
/// <remarks>
/// Implement this interface only when the function can directly return without waiting for the operation to complete.
/// If it is confirmed that this function needs to be waited for most of the time,
/// then please implement interface <seealso cref="IAsyncExecutable"/>.
/// </remarks>
/// <seealso cref="ValueTask"/>
/// <seealso cref="IAsyncExecutable"/>
public interface IValueAsyncExecutable
{
    /// <summary>
    /// <c>true</c> means <see cref="ExecuteAsync"/> will be executed in awaiting manner;
    /// <c>false</c> means <see cref="ExecuteAsync"/> won't be paused but will run in the background.
    /// Default value is false since most of async methods don't need to be awaited.
    /// </summary>
    bool Block => false;

    /// <summary>
    /// Asynchronous executable method using <see cref="ValueTask">value type</see> as the return value.
    /// </summary>
    /// <remarks>
    /// To implement this method,
    /// <list type="bullet">
    /// <item>
    /// It may be necessary
    /// to <b>manually implement parameter capture</b> to avoid context inconsistency.
    /// </item>
    /// <item>
    /// Use <c>async</c> and <c>await</c> to decorate this method when have async function calls inside the body.
    /// Otherwise, the method may not run in expected way, no checkpoint will be generated, the method may run synchronously.
    /// </item>
    /// </list>
    /// </remarks>
    /// <seealso cref="ValueTask"/>
    /// <seealso cref="IAsyncExecutable"/>
    ValueTask ExecuteAsync();
}