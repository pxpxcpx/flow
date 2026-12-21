using System.Diagnostics;
using Flow.Core.Abstractions.Enums;
using Flow.Core.Abstractions.Interfaces;
using Flow.Core.Models.Context;
using Flow.Core.Models.Controlling;
using Flow.Shared.Abstractions;
using Flow.Shared.Enums;
using Flow.Shared.Exceptions;
using Flow.Shared.Infrastructures;
using Flow.Shared.Results;
using Flow.Shared.Utils;
using ExecutionContext = Flow.Core.Models.Context.ExecutionContext;

namespace Flow.Core.Runtime;

/// <summary>
/// The executor of the <see cref="Function"/>.
/// </summary>
public sealed class Executor : IDisposable, IStateMachine<ExecutorStates, ExecutorEvents>, IProcessControllable
{
    /// <summary>
    /// Indicates whether the execution has completed successfully.
    /// </summary>
    private bool _completed;

    /// <summary>
    /// <c>true</c> when cancellation requested or exit reached.  
    /// </summary>
    private bool _completionRequested;

    /// <summary>
    /// Root frame, created only when an execution start.
    /// </summary>
    private readonly Frame _root;

    /// <summary>
    /// Temporary storage of frame, used to looking for related frame by the function.
    /// </summary>
    private Dictionary<Function, Frame> _frameCache = new();

    //
    // We deleted the field "_cfr"(current frame) and "_current"(current node)
    // Since although the "Call" function invokes parallel asynchronous nodes in different functions,
    // some nodes may call the "OnComplete" function after completing their tasks.
    // And both of these functions use the current frame, but they may come from different functions.
    // Using global field to storage the "only one function" may cause inconsistency
    // during above asynchronous operation. 
    //
    /// <summary>
    /// Queue of frames ready to be executed.
    /// </summary>
    private Queue<Frame> _readyFrames = new();

    /// <summary>
    /// Count of frames request to be executed.
    /// </summary>
    private DynamicCountdown _requestedFrameCount = new(0);

    /// <summary>
    /// Count of frames pended.
    /// </summary>
    private DynamicCountdown _pendingFrameCount = new(0);

    /// <summary>
    /// Token source dispatching tokens to components and nodes to cancel the execution.
    /// Canceled when internal cancellation occurs or caller <see cref="_ct"/> cancelled.
    /// </summary>
    private readonly CancellationTokenSource _cts = new();

    /// <summary>
    /// Token to cancel the execution. Dispatched and will be called by the caller.
    /// </summary>
    private readonly CancellationToken _ct;

    /// <summary>
    /// Token source dispatching tokens to components and nodes to pause or resume the execution.
    /// Triggered when caller <see cref="_ct"/> cancelled.
    /// </summary>
    private readonly PauseTokenSource _pts = new();

    /// <summary>
    /// Token to pause or resume the execution. Dispatched and will be called by the caller.
    /// </summary>
    private readonly PauseToken _pt;

    /// <inheritdoc />
    public ExecutorStates State { get; private set; }

    /// <inheritdoc />
    public ExecutorStates PreviousState { get; private set; }

    /// <summary>
    /// Result of the execution.
    /// </summary>
    public VoidResult? Result { get; private set; }

    /// <summary>
    /// Initialize an executor.
    /// </summary>
    /// <param name="function"></param>
    /// <param name="executionContext"></param>
    /// <exception cref="ArgumentNullException"></exception>
    public Executor(Function function, ExecutionContext? executionContext = null)
    {
        _pt = _pts.Token;
        _ct = _cts.Token;

        _root = CreateFrame(function, function.Entry.RuntimeId, null, executionContext);

        State = ExecutorStates.Ready;
        Fire(ExecutorEvents.Initialize);
    }

    /// <summary>
    /// Check if this is the exit.
    /// </summary>
    /// <returns></returns>
    private bool IsExit(Frame frame, INode node)
        => Equals(frame.Function.Exit, node);

    /// <summary>
    /// Execute the script.
    /// </summary>
    public async Task ExecuteAsync()
    {
        // Add the root to queue and signal.
        _readyFrames.Enqueue(_root);
        _requestedFrameCount.Increase(1);

        // Add the entry and signal.
        _root.RequestedNodes.Enqueue(_root.Function.Entry.RuntimeId);
        _root.RequestedCount.Increase(1);

        // Await the main loop.
        await FrameLoop();
    }

    private static Frame CreateFrame(Function function, Guid entryGuid, Guid[]? returnGuids, ExecutionContext? context)
        => new(function, entryGuid, context);

    /// <summary>
    /// Main loop of execution. Invoke a frame and its sub frames iteratively.
    /// </summary>
    private async Task<VoidResult> FrameLoop() // TODO
    {
        var success = false;

        // TODO: frame and node loop
        await _requestedFrameCount.WaitAsync();
        var frame = _readyFrames.Dequeue();

        while (true)
        {
            // check the status
            if (_completionRequested || _completed)
                break;
            if (_pt.IsPaused)
                await _pt.WaitWhilePausedAsync(_ct);

            // wait for execution request
            await frame.RequestedCount.WaitAsync(null, _ct);

            // check for executor state
            var lfs = State.ExtractFieldIn(ExecutorStates.LifecycleMask, ExtractState);
            if (lfs is ExecutorStates.Suspended or ExecutorStates.Finished)
                return VoidResult.Completed();

            // get the available node
            var nid = frame.RequestedNodes.Dequeue();
            var n = frame.Function.GetNode(nid);

            // if (IsExit(frame, n))
            // {
            //     GotoCallerFrame(frame);
            //     frame.RequestedCount.Increase(1);
            //     continue;
            // }

            ExecuteSingle(frame, n);

            var nextIds = MoveNext(frame, n);

            // If the node does not have a subsequent node.
            if (nextIds is null || nextIds.Length == 0) continue;

            // Enqueue subsequent nodes.
            EnqueueNodes(frame, nextIds);
        }

        return success ? VoidResult.Ok() : VoidResult.Completed();
    }

    /// <summary>
    /// 
    /// </summary>
    private async Task InvokeAvailableNodes(Frame frame)
    {
        
    }

    /// <summary>
    /// Assign the arguments, invoke a single node and return.
    /// </summary>
    /// <param name="frame"></param>
    /// <param name="node">Single node to be invoked.</param>
    private void ExecuteSingle(Frame frame, INode node) // TODO
    {
        if (!node.IsEnabled)
            return;

        // If the node has unfilled values:
        if (node.GetUnfilledRequiredValues().Any())
        {
            if (!TryGetValueFromSource(frame, node))
            {
                node.Fire(NodeEvents.Suspend);
                return;
            }
        }

        // If the node requires an instance.
        // ReSharper disable once SuspiciousTypeConversion.Global
        if (node is IInstanceRequired)
        {
            if (!TryAssignContextToNode(frame, node))
            {
                node.Fire(NodeEvents.Suspend);
                return;
            }
        }

        var success = true;
        frame.ExecutingCount.Increase(1);
        node.Fire(NodeEvents.Start);

        // Attention:
        // If the same node implements both synchronous and asynchronous interfaces,
        // only the synchronous method will be executed.
        switch (node)
        {
            // If possible, execute this method on the node.
            case IExecutableNode en:
            {
                success = ExecuteExecutable(frame, en);
                break;
            }

            // Execute asynchronously if the node implements the IAsyncExecutableNode.
            case IAsyncExecutableNode aen:
            {
                ExecuteAsyncExecutable(frame, aen);
                break;
            }

            case IValueAsyncExecutableNode van:
            {
                ExecuteValueAsyncExecutable(frame, van);
                break;
            }

            // Function node
            case IFunction fn:
            {
                GotoSubFunction(frame, fn);
                break;
            }

            default:
                return;
        }

        node.Fire(NodeEvents.Complete);
        if (success) node.Fire(NodeEvents.Success);

        // TODO: separation for processing and value
        if (!AssignResults(frame, node))
            Result = VoidResult.Err(new ValueAssignmentException());
    }

    /// <summary>
    /// Execute an <see cref="IExecutable">executable</see> node.
    /// </summary>
    private bool ExecuteExecutable(Frame frame, IExecutableNode en)
    {
        try
        {
            en.Execute();
        }
        catch (Exception ex)
        {
            OnNodeError(ex, en);
            return false;
        }

        OnNodeCompleted(frame, en);
        return true;
    }

    /// <summary>
    /// Execute an <see cref="IAsyncExecutable">async executable</see> node.
    /// </summary>
    private void ExecuteAsyncExecutable(Frame frame, IAsyncExecutableNode aen)
    {
        aen.ExecuteAsync()
            .Forget(ex => OnNodeError(ex, aen),
                () => { OnNodeCompleted(frame, aen); });
    }

    /// <summary>
    /// Execute a <see cref="IValueAsyncExecutable">value-async executable</see> node.
    /// </summary>
    private void ExecuteValueAsyncExecutable(Frame frame, IValueAsyncExecutableNode van)
    {
        van.ExecuteAsync()
            .Await(ex => OnNodeError(ex, van),
                () => { OnNodeCompleted(frame, van); });
    }

    /// <summary>
    /// Handle exceptions during the node execution.
    /// </summary>
    /// <param name="ex"></param>
    /// <param name="node"></param>
    private static void OnNodeError(Exception ex, INode node)
    {
        node.Fire(NodeEvents.Fail);
        var result = node.Result;
        Debug.WriteLine($"Exception detected: {ex.Message}, result: {result}");
    }

    /// <summary>
    /// Operations after the completion of the node execution.
    /// </summary>
    /// <param name="frame"></param>
    /// <param name="node"></param>
    private void OnNodeCompleted(Frame frame, INode node)
    {
        if (_completed) return;
        frame.ExecutingCount.Decrease(1);

        // When a (async) node completed its execution, we only need to check if the node is the exit.
        // If it is one exit:
        if (IsExit(frame, node))
        {
            // Set the _completed to true.
            if (frame.PendingCount.CurrentCount == 0 || frame.Function.ExitImmediately)
                RequestCompleteInternal();

            // And call function Execute(...) to finish.
            frame.RequestedCount.Increase(1);
            return;
        }

        // It isn't:
        // Call function Execute(...) to execute.
        frame.RequestedCount.Increase(1);

        // TODO
        Debug.WriteLine(
            $"Completed node: {node.RuntimeId}, Current frame pending count: {frame.PendingCount.CurrentCount}");
    }

    private void EnqueueNodes(Frame frame, Guid[] nextIds)
    {
        foreach (var nextId in nextIds)
        {
            frame.RequestedNodes.Enqueue(nextId);
            frame.RequestedCount.Increase(1);
        }
    }

    /// <summary>
    /// Move to next nodes.
    /// </summary>
    /// <param name="node">Current node</param>
    /// <returns></returns>
    private static Guid[]? MoveNext(Frame frame, INode node)
    {
        if (node is not IControlStatement csn)
            return frame.Function.GetRuntimeGuid(node) is not { } id ? null : frame.Function.GetNextProgressNodes(id);

        var i = csn.ReturnedPort;
        return frame.Function.GetRuntimeGuid(node) is not { } cid ? null : frame.Function.GetNextProgressNodes(cid, i);
    }

    /// <summary>
    /// Check the stack and return to origin function (caller).
    /// </summary>
    private void GotoCallerFrame(Frame current)
    {
        var p = current.Parent;

        if (p is null || p == _root)
        {
            RequestCompleteInternal();
            return;
        }

        CopyOutputs(current.Function, p.Function.GetNode(current.ReturnTo![0]));

        _readyFrames.Enqueue(p);
        _pendingFrameCount.Decrease(1);
        _requestedFrameCount.Increase(1);
    }

    private void GotoSubFunction(Frame cfr, IFunction f)
    {
        if (f is not Function fn)
            throw new InvalidOperationException();

        var returnPoint = cfr.Function.GetNextProgressNodes(fn.RuntimeId);
        // var nfr = CreateFrame(fn);

        CopyInputs(fn, fn.Entry);
    }

#if false
    private void SwitchToSubFunction(IFunction node) // TODO
    {
        if (node is not Function f)
            throw new InvalidOperationException();

        // backup(NOT reference copy) _cpq          -> var backup
        var backup = Clone(_currentPendingNodes);
        var pair = new KeyValuePair<Function, Queue<INode>>(_function, backup);

        // function(with backup)                    -> _backupStack
        _backupStack.Push(pair);

        // result of the previous node (Re-assign)  -> function.Entry
        CopyInputs(f, f.Entry);

        // node.Entry                               -> _currentPendingQueue
        _function = f;
        _currentPendingNodes.Enqueue(f.Entry);
    }
#endif

    /// <summary>
    /// Clone the node queue.
    /// </summary>
    /// <param name="nodes"></param>
    /// <returns></returns>
    private static Queue<INode> Clone(Queue<INode> nodes)
        => new(nodes);

    /// <summary>
    /// Get results from a node, and pass them according to connections. (Actively pass values)
    /// </summary>
    /// <param name="node">The node has completed processing and is ready to transmit the results to the next node</param>
    /// <returns></returns>
    private static bool AssignResults(Frame frame, INode node) // TODO
    {
        if (frame.Function.GetRuntimeGuid(node) is not { } rt) return false;
        if (frame.Function.GetVariableTarget(rt) is not { } targets) return false;

        var success = true;
        foreach (var p in targets)
        {
            var targetNode = frame.Function.GetNode(p.NodeId);
            if (node is IFunction fn)
                targetNode = fn.Entry;

            var value = node.GetOutput(p.Index);
            if (!targetNode.Assign(p.Index, value))
            {
                success = false;
                continue;
            }

            // TODO: separation for processing and value
            // TryEnqueueIfNodeIsWaiting(targetNode);
        }

        return success;
    }

    /// <summary>
    /// Get results from related value sources. (Passive value retrieval)
    /// </summary>
    /// <param name="node">Node that requires passing values</param>
    /// <returns></returns>
    private static bool TryGetValueFromSource(Frame frame, INode node)
    {
        if (frame.Function.GetRuntimeGuid(node) is not { } rt) return false;
        if (frame.Function.GetSourceVariableConnections(rt) is not { } source) return false;

        var success = true;
        foreach (var p in source)
        {
            var sn = frame.Function.GetNode(p.Source.NodeId);
            object? value;

            // If the value source is a value generator
            if (sn is IValueGeneratorNode gen)
            {
                // then execute it because it's passive.
                gen.Execute();
                value = gen.Outputs;
            }
            else
            {
                value = sn.GetOutput(p.Source.Index);
            }

            if (!node.Assign(p.Target.Index, value))
                success = false;
        }

        return success;
    }

    /// <summary>
    /// Try to get a context from the ExecutionContext, and pass it to the node.
    /// <remarks>The node must implements <see cref="IInstanceRequired"/>.</remarks>
    /// </summary>
    private static bool TryAssignContextToNode(Frame frame, INode node)
    {
        if (frame.Function.GetRuntimeGuid(node) is not { } rt) return false;
        if (frame.Function.GetRelatedContext(rt) is not { } rc) return false;

        try
        {
            ((IInstanceRequired)node).Instance = frame.ExecutionContext.TryFindContextObject(rc);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Resend one node's inputs to the other one.
    /// </summary>
    /// <remarks>Ensure two nodes' input metadata can be match.</remarks>
    private static bool CopyInputs(INode source, INode target)
    {
        // Match two nodes' metadata
        if (source.InputVariableMetadata is null
            || target.InputVariableMetadata is null
            || source.Inputs is null || target.Inputs is null
            || source.InputVariableMetadata.Length != target.InputVariableMetadata.Length)
            return false;

        for (var i = 0; i < source.Inputs.Length; i++)
            target.Inputs[i] = source.Inputs[i];

        return true;
    }

    private bool CopyOutputs(INode source, INode target)
    {
        // TODO
        return true;
    }

    /// <summary>
    /// Find the state by related binary/int code.
    /// </summary>
    private static ExecutorStates ExtractState(int code)
        => code switch
        {
            2 => ExecutorStates.Ready,
            4 => ExecutorStates.Running,
            8 => ExecutorStates.Suspended,
            16 => ExecutorStates.Finished,
            32 => ExecutorStates.Unspecified,
            64 => ExecutorStates.Faulted,
            128 => ExecutorStates.Successful,
            _ => ExecutorStates.None
        };

    /// <summary>
    /// Find the event by related binary/int code.
    /// </summary>
    private static ExecutorEvents ExtractEvent(int code)
        => code switch
        {
            1 => ExecutorEvents.Initialize,
            2 => ExecutorEvents.Start,
            3 => ExecutorEvents.Suspend,
            4 => ExecutorEvents.Pause,
            5 => ExecutorEvents.Resume,
            6 => ExecutorEvents.Cancel,
            7 => ExecutorEvents.Complete,
            8 => ExecutorEvents.Reset,
            16 => ExecutorEvents.Unspecified,
            32 => ExecutorEvents.Success,
            48 => ExecutorEvents.Fail,
            _ => ExecutorEvents.None
        };

    /// <inheritdoc />
    public bool Fire(ExecutorEvents @event)
    {
        PreviousState = State;
        var pr = State;

        var lifeCycleEvent = @event.ExtractFieldIn(ExecutorEvents.LifecycleMask, ExtractEvent);
        var procEvent = @event.ExtractFieldIn(ExecutorEvents.ResultMask, ExtractEvent);
        var lifecycleState = pr.ExtractFieldIn(ExecutorStates.LifecycleMask, ExtractState);

        if (lifeCycleEvent == ExecutorEvents.Reset)
        {
            State = ExecutorStates.Ready | ExecutorStates.Unspecified;
            return true;
        }

        ExecutorStates? l = (lifecycleState, lifeCycleEvent) switch
        {
            // * --None--> *
            (_, ExecutorEvents.None) => pr,
            // Idle -> *
            (ExecutorStates.None, ExecutorEvents.Initialize) => ExecutorStates.Ready,
            // Ready -> *
            (ExecutorStates.Ready, ExecutorEvents.Start) => ExecutorStates.Running,
            (ExecutorStates.Ready, ExecutorEvents.Suspend) => ExecutorStates.Suspended,
            // Running -> *
            (ExecutorStates.Running, ExecutorEvents.Pause) => ExecutorStates.Suspended,
            (ExecutorStates.Running, ExecutorEvents.Suspend) => ExecutorStates.Suspended,
            (ExecutorStates.Running, ExecutorEvents.Cancel) => ExecutorStates.Finished,
            (ExecutorStates.Running, ExecutorEvents.Complete) => ExecutorStates.Finished,
            // Suspended -> *
            (ExecutorStates.Suspended, ExecutorEvents.Resume) => ExecutorStates.Running,
            (ExecutorStates.Suspended, ExecutorEvents.Cancel) => ExecutorStates.Finished,
            _ => null
        };

        var r = procEvent switch
        {
            ExecutorEvents.Unspecified => ExecutorStates.Unspecified,
            ExecutorEvents.Success => ExecutorStates.Successful,
            ExecutorEvents.Fail => ExecutorStates.Faulted,
            _ => ExecutorStates.Unspecified
        };

        if (l is null) return false;
        State = l.Value | r;
        return true;
    }

    private void OnError(Exception exception)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Stop the execution temporarily.
    /// </summary>
    public void Pause()
    {
        Fire(ExecutorEvents.Pause);
    }

    /// <summary>
    /// Restart the execution.
    /// </summary>
    public void Resume()
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Cancel and terminate the execution.
    /// </summary>
    public void Cancel()
    {
        throw new NotImplementedException();
    }

    private void RequestCompleteInternal()
    {
        _completionRequested = true;

        var ok = false;

        if (ok) // sth else here
        {
            Fire(ExecutorEvents.Complete);
            _completed = true;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _cts.Dispose();
    }
}