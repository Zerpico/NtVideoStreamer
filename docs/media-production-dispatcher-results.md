# Production dispatcher validation

The production `MediaPacketDispatcher` was exercised in Release on the local
Windows/.NET 10 environment (12 logical processors).

Four concurrent journals/dispatchers each delivered 600 unique packets to 500
bounded asynchronous readers: 2000 logical consumers and 1.2 million deliveries.
Every consumer checked packet sequence. No muxer or network transport was used.

Initial run: 854 ms including setup and teardown; process CPU average 11.36%,
maximum 100-ms sample 34.77%, peak working set 59.2 MiB, peak process threads 42.
Only eight CPU samples were collected. This short correctness/load smoke test
does not establish sustained CPU, memory usage, or reliable tail latency and is
not directly comparable with the longer experimental benchmark series.

Individual queue reads use per-reader locks rather than the dispatcher lock.
Tests also verify that a stalled reader overruns without interrupting a healthy
reader, and journal termination wakes readers and rejects further attachments.
Pump cleanup closes remaining queues even on an unexpected failure.

Dispatcher groups remain per-channel (default one); a global execution budget
has not yet been implemented. This is not validation of 2000 network connections.

## Repeated production run

After one warm-up, ten rounds of the same four-channel workload completed
12 million sequence-validated deliveries in 8741 ms. Process CPU average was
13.93%, p95 38.41%, and maximum 100-ms sample 46.91% (87 samples). Peak working
set was 82.2 MiB and process thread count 44. Total process allocations were
1,867,221,712 bytes including setup/teardown and monitoring. Rounds recreate
readers; this is not one sustained set of 2000 connections.

The allocation rate remains significant: bounded retained memory does not imply
low GC pressure. Allocation profiling is still needed before claiming the low-GC
goal is met. These counters do not identify which allocations belong to queues,
async waits, test infrastructure, or monitoring.

Additional tests cover 32 concurrent attachments during publication and selected
video-track keyframe gating. Overflowed delivery readers are now removed from
active fan-out immediately; oversized replay returns without registering one.

## Allocation attribution follow-up

An isolated 500-reader/600-packet test separates reader attachment from delivery.
Attachment costs approximately 0.9 MB. With explicit sequence checks rather than
xUnit assertions in the per-packet hot path, delivery costs 63.9–66.4 MB in the
control run (about 288000–300000 empty-read waits). This includes producer and
test overhead, not only dispatcher allocations.

An intermediate run enabled Channel SingleReader/SingleWriter hints and observed
59.7–66.5 MB, but the control without those hints was similar. The hints were
therefore removed; no measurable queue optimization is claimed. The original
assertion-heavy diagnostic allocated 263–422 MB, showing why assertions must not
be included in allocation hot paths. A sampled allocation profile is still needed
to identify the remaining roughly 220 bytes per delivery/wait in this workload.

```powershell
dotnet test tests/Core.Tests/Core.Tests.csproj -c Release --no-restore --filter FullyQualifiedName~ProductionDispatcherLoadTests --logger "trx;LogFileName=production-dispatcher.trx"
```
