namespace Flow.Shared.Utils;

/// <summary>
/// Extension/static methods for <see cref="Task"/>.
/// </summary>
public static class TaskExtensions
{
    /// <param name="task"></param>
    extension(Task task)
    {
        //
        // Some AI told us that this method "Await" isn't safe in many cases,
        // cause it uses "async void".
        //

        /// <summary>
        /// Fire and forget safely.
        /// Used to call asynchronous <see cref="Task"/> methods within synchronous methods.
        /// </summary>
        /// <param name="onError">Error handler.</param>
        /// <param name="onCompleted">Will be invoked when task complete.</param>
        public async void Forget(Action<Exception>? onError = null, Action? onCompleted = null)
        {
            try
            {
                await task;
            }
            catch (Exception ex)
            {
                onError?.Invoke(ex);
            }
            finally
            {
                onCompleted?.Invoke();
            }
        }

        // 
        // And here's AI's better solution:
        // Usage of function "ContinueWith(Action<Task>)" may allocate a new delegate of Action<Task>.
        // 

        /// <summary>
        /// Safer version of <see cref="TaskExtensions.Forget"/>
        /// using built-in task function <see cref="Task.ContinueWith(Action{Task},TaskContinuationOptions)"/>.
        /// </summary>
        /// <param name="onError">Will call after task internal error occurs.</param>
        /// <param name="onCompleted">Will call when task is completed successfully.</param>
        /// <param name="option"><seealso cref="TaskContinuationOptions"/></param>
        public void SetCallback(Action<Exception>? onError = null, Action? onCompleted = null,
            TaskContinuationOptions option = TaskContinuationOptions.RunContinuationsAsynchronously)
        {
            task.ContinueWith(CallbackFunc, option);
            return;

            void CallbackFunc(Task task)
            {
                if (task.IsFaulted)
                    onError?.Invoke(task.Exception);

                onCompleted?.Invoke();
            }
        }

        // Test required:
        /// <summary>
        /// Block the current thread and execute asynchronous methods in a synchronous manner.
        /// </summary>
        /// <remarks>
        /// If the method has keyword <c>await</c> or captures the context within itself,
        /// then it may cause a deadlock.
        /// <example>
        /// DO NOT use this method in situations below:
        /// <code>
        /// async Task Foo()
        /// {
        ///     await Bar(); // another async task, may capture the current context
        /// }
        /// Foo().Block(); // don't do this
        /// </code>
        /// </example>
        /// </remarks>
        /// <param name="onError"></param>
        /// <param name="onCompleted"></param>
        public void Block(Action<Exception> onError, Action onCompleted)
        {
            try
            {
                // Here, we have replaced RunSynchronously() with GetAwaiter().GetResult()
                // to avoid the situation where the task has already been completed.
                // e.g. Task Foo() => Task.Completed; Foo().Block();
                // In above case, using RunSynchronously() will cause
                // an InvalidOperationException: RunSynchronously may not be called on a task that has already completed. 
                task.GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                onError.Invoke(ex);
            }
            finally
            {
                onCompleted.Invoke();
            }
        }
    }

    extension<T>(Task<T> task)
    {
        public async void Await(Action<Exception>? onError = null, Action<T?>? onCompleted = null)
        {
            T? result = default;

            try
            {
                result = await task;
            }
            catch (Exception ex)
            {
                onError?.Invoke(ex);
            }
            finally
            {
                onCompleted?.Invoke(result);
            }
        }

        public void SetCallback(Action<Exception>? onError = null, Action<T?>? onCompleted = null)
        {
            
        }
    }

    /// <param name="valueTask"></param>
    extension(ValueTask valueTask)
    {
        /// <summary>
        /// Fire and forget safely.
        /// Used to call asynchronous <see cref="ValueTask"/> methods within synchronous methods.
        /// </summary>
        /// <param name="onError">Error handler.</param>
        /// <param name="onCompleted">Will be invoked when task complete.</param>
        public async void Await(Action<Exception>? onError = null, Action? onCompleted = null)
        {
            try
            {
                await valueTask;
            }
            catch (Exception ex)
            {
                onError?.Invoke(ex);
            }
            finally
            {
                onCompleted?.Invoke();
            }
        }
    }

    extension<T>(ValueTask<T> valueTask)
    {
    }
}