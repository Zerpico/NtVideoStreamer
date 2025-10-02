using System.Threading.Tasks.Dataflow;

namespace NtStreamer.Core.Dataflow;

public interface IStage<TInput, TOutput>
{
    ITargetBlock<TInput> Input { get; }
    ISourceBlock<TOutput> Output { get; }
    void Start();
    void Stop();
}
