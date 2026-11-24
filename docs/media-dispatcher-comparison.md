# Four-channel execution-model experiment

Two Release runs on the local Windows/.NET 10 environment. Four independent
production MediaPacketJournal instances run concurrently, each publishing 3000
unique PooledMediaPacket objects to 500 logical consumers. Total: 12000 published
packets and 6000000 consumer callbacks per run. Sequence order is checked for each
consumer. Producers pause every 30 packets using Task.Delay(1).

| Model | Total elapsed | Process CPU | Process allocations including setup | Per-channel delivery p99 |
|---|---:|---:|---:|---:|
| 500 independent readers/channel | 2.69–2.76 s | 9.47–12.69 s | 169.4–176.6 MB | 263–2582 ms |
| 4 async pumps/channel | 1.53–1.53 s | 234–328 ms | 19.3 MB | 0.48–2.23 ms |
| 4 dedicated threads/channel | 1.51–1.53 s | 109–141 ms | 19.1 MB | 0.37–0.54 ms |

These are ranges across two runs, not statistical confidence intervals. Grouped
models have 16 pumps/threads total. Dedicated threads showed lower CPU and more
consistent delivery latency in this particular multi-channel experiment. The
earlier single-channel experiment did not show the same advantage.

CPU and allocation values printed by individual channel scenarios overlap and
must not be added. Only TOTAL values are used above; these include packet setup,
validation and reporting, not just journal operations. Channel setup/start is
staggered: all channels overlap, but they do not share one publication start barrier.

The grouped callback is synchronous and borrows a packet, performs refcount
operations and checks sequence. There is no real subscriber, muxer, network I/O,
slow-client queue, or live attach/replay in this experiment. This is not a claim
of serving 2000 real connections. Both grouped models also avoid the current
journal's expensive all-reader retention scans by having fewer journal cursors.

Reproduce:

```powershell
dotnet test tests/Core.Tests/Core.Tests.csproj -c Release --no-restore --filter FullyQualifiedName~FourChannelsWithFiveHundredConsumersEach --logger "trx;LogFileName=dispatcher-four-channels.trx"
```

Next validation: bounded asynchronous consumers and slow-client isolation,
shared worker-budget sweeps, a common start barrier and longer repeated runs.
Production execution remains unchanged.
