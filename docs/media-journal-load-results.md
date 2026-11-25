# Initial journal load measurements

Release, .NET 10.0.12, Windows x64, local development machine. These are diagnostic
measurements, not stable benchmark scores. No baseline comparison or CPU profiling
was performed. The test runner and scheduling affect process-wide allocations.

Run:

```powershell
dotnet test tests/Core.Tests/Core.Tests.csproj -c Release --no-restore --filter FullyQualifiedName~MediaJournalLoadTests --logger "trx;LogFileName=media-journal-load.trx"
```

Each concurrent scenario publishes 6000 alternating preallocated video/audio
packets. All readers consume all packets. Paced scenarios pause after every ten
packets using Task.Delay(1); Windows timer resolution made runs approximately nine
seconds, so this is not a precise real-time source simulation. Video packets are
all marked keyframes. This stresses retention and notifications, not long-GOP
decoding. Timings below are journal Append, not MediaChannel.Publish.

| Readers | Paced | Elapsed ms | Append p95 µs | p99 µs | Max µs | Process allocated bytes | Waits |
|---:|:---:|---:|---:|---:|---:|---:|---:|
| 1 | No | 1.9 | 1.2 | 1.9 | 39.9 | 207184 | 905 |
| 10 | No | 40.8 | 7.6 | 141.1 | 1163.1 | 306784 | 1624 |
| 100 | No | 146.3 | 177.0 | 614.8 | 1507.6 | 1500152 | 8960 |
| 1 | Yes | 9013.2 | 4.3 | 10.0 | 50.4 | 251632 | 611 |
| 10 | Yes | 9013.0 | 8.5 | 19.5 | 2145.6 | 1262072 | 6485 |
| 100 | Yes | 9031.1 | 24.0 | 163.8 | 677.1 | 11018512 | 67928 |

All seven scenarios passed. A separate 10000-cycle allocated-packet and
attach/read/detach scenario kept at most 64 retained packet objects, reported
Overrun for the stalled reader, and released all packet references on disposal.
This does not measure payload-pool retained memory or process working set.

Assertions were deliberately excluded from measured per-packet loops: an initial
run showed substantial allocation from test assertions themselves.

## Conclusions and remaining work

- The concurrent waiting path is not allocation-free; reader count increases its
  allocation and scheduling costs.
- Burst Append tail latency rises with reader count. Shared-lock contention and
  repeated reader scans are candidates, not yet profiled root causes.
- No claim of an improvement over the old implementation can be made without a
  comparable baseline.
- Still needed: multiple repeated runs, unique sequence validation, realistic GOP
  lengths, actual MediaChannel publication/telemetry cost, delayed rather than
  permanently stalled readers, retained-byte and pool-memory measurements, and
  profiling before choosing an optimization.
