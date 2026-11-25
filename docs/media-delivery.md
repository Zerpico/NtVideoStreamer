# Media delivery contracts

`MediaChannel` publishes into a bounded, publication-ordered journal. It does not
invoke packet consumers synchronously. A reader has exactly one consumer and must
be disposed. Every successful read transfers one packet reference to the caller.
Published packet metadata and payload must not be mutated while references exist.

## Retention

- `Common.JournalMaxPackets`: hard entry limit, positive; default 4096.
- `Common.JournalMaxBytes`: hard limit on retained allocated payload capacity,
  positive; default 33554432. Reader-held packets, muxer and network buffers are
  outside this limit.
- `Common.CacheGops`: positive number of indexed startup GOPs per video track.
  New subscriptions currently choose the latest available entry point.
- `Common.CacheMaxDurationMs`: positive audio-only startup history window.

Unread history can outlive the startup window while active readers need it, but
never overrides hard limits. Falling behind the retained head returns `Overrun`;
the base subscriber closes instead of silently decoding after dropped packets.
An oversized packet invalidates retained history and wakes readers to report the
gap. Audio/video timestamps are preserved, not independently rebased.

The obsolete `CacheMaxPackets` and `ParallelFanoutThreshold` settings are removed.
Use the journal limits instead; no parallel packet fan-out is performed.

## Discontinuities and configuration

The journal preserves publication order even when timestamps move backwards.
Audio-only retention uses the latest published decode timestamp as its window
reference; a backwards jump does not rewrite already retained packets. This is
not seamless timeline repair. Producers must replace/restart a channel for a
timeline discontinuity requiring a fresh muxer or decoder epoch.

Track configuration remains separate from packet retention. There is currently
no versioned configuration event in the reader contract. A producer must restart
the channel when a configuration change requires reinitializing existing
consumers; seamless codec changes are not supported by this contract.
# Dispatcher queue and idle lifecycle

Delivery queues are bounded by both `SubscriberMaxPackets` (default 4096) and
`SubscriberMaxBytes` (default 32 MiB). The byte count uses packet `AllocatedSize`
and accounts for queued references, not uniquely owned payload memory. Reading a
packet removes it from the queue budget; in-flight consumer processing is excluded.
Exceeding either bound closes/drains the reader with `Overrun`.

An empty dispatcher immediately releases its journal cursor on last detach and
parks without consuming publications. A new attachment establishes replay/live
again and resumes the same pump. Cursor disposal wakes pending journal waits;
no additional publication is needed to release idle history retention.
Unexpected pump exceptions are logged and remain available on its completion task.
The `NtStreamer.MediaDelivery` meter exports queue-overrun and pump-failure counters
through the configured OpenTelemetry pipeline. Queue occupancy gauges are deferred.
Live dispatcher pumps share a process-wide execution budget of
`max(1, Environment.ProcessorCount / 2)` concurrent batches. Each batch contains
at most 64 packets; permits are released before waiting for publications or readers.
Synchronous attachment/replay is outside this budget. This is an initial fixed
budget, not a configurable global scheduler or a measured optimal worker count.
