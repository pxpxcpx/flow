namespace Flow.Shared.Abstractions;

/// <summary>
/// Defines the interface for an asynchronously executable object that using <see cref="Task"/>.
/// </summary>
/// <seealso cref="Task"/>
/// <seealso cref="IValueAsyncExecutable"/>
public interface IAsyncExecutable
{
    /// <summary>
    /// <c>true</c> means <see cref="ExecuteAsync"/> will be executed in awaiting manner;
    /// <c>false</c> means <see cref="ExecuteAsync"/> won't be paused but will run in the background.
    /// Default value is false since most of async methods don't need to be awaited.
    /// </summary>
    bool Block => false;
    
    /// <summary>
    /// Methods that need to be executed asynchronously.
    /// </summary>
    /// <remarks>
    /// To implement this method,
    /// <list type="bullet">
    /// <item>
    /// It may be necessary
    /// to <b>manually implement parameter capture</b> to avoid context inconsistency.
    /// </item>
    /// <item>
    /// If this method has the possibility of directly returning without performing any asynchronous operations,
    /// please consider implementing another interface <see cref="IValueAsyncExecutable"/>.
    /// </item>
    /// </list>
    /// </remarks>
    /// <seealso cref="Task"/>
    /// <seealso cref="IValueAsyncExecutable"/>
    Task ExecuteAsync();
}