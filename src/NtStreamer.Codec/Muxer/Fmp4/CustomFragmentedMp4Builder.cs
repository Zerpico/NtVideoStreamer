using SharpISOBMFF;
using SharpMP4.Builders;
using SharpMP4.Common;
using SharpMP4.Tracks;

namespace NtStreamer.Codec.Muxer.Fmp4;

internal sealed class CustomFragmentedMp4Builder : IMp4Builder
{
    private sealed class MediaFragment
    {
        public MediaFragment(IStorage storage, ulong startTime, uint[] sampleSizes, uint[] sampleDurations,
            int[] compositionOffsets)
        {
            Storage = storage;
            StartTime = startTime;
            SampleSizes = sampleSizes;
            SampleDurations = sampleDurations;
            CompositionOffsets = compositionOffsets;
        }

        public ulong StartTime { get; }
        public uint[] SampleSizes { get; }
        public uint[] SampleDurations { get; }
        public int[] CompositionOffsets { get; }
        public IStorage Storage { get; }
    }

    private sealed class TrackContext
    {
        public TrackContext(ITrack track, IStorage storage)
        {
            Track = track;
            CurrentFragments = storage;
        }

        public ITrack Track { get; }

        public ulong StartTime { get; set; }
        public ulong EndTime { get; set; }
        public List<uint> SampleSizes { get; } = new();
        public List<uint> SampleDurations { get; } = new();
        public List<int> CompositionOffsets { get; } = new();
        public uint FragmentCounts { get; set; }

        public IStorage CurrentFragments { get; set; }
        public Queue<MediaFragment> ReadyFragments { get; } = new();
    }

    public uint MovieTimescale { get; set; } = 1000;

    public IMp4Logger Logger { get; set; } = new DefaultMp4Logger();

    private readonly IMp4Output _output;
    private readonly ulong _maxFragmentLengthInMs;
    private readonly ulong _durationInMs;
    private readonly ITemporaryStorageFactory _storageFactory = new TemporaryMemoryStorageFactory();
    private readonly Dictionary<uint, TrackContext> _trackContexts = new();

    private uint _moofSequenceNumber = 1;

    public CustomFragmentedMp4Builder(IMp4Output output, ulong maxFragmentLengthInMs, ulong durationInMs = 0)
    {
        _output = output;
        _maxFragmentLengthInMs = maxFragmentLengthInMs;
        _durationInMs = durationInMs;
    }

    public void AddTrack(ITrack track)
    {
        uint trackId = GetNextTrackId();
        track.TrackID = trackId;
        _trackContexts.Add(trackId, new TrackContext(track, _storageFactory.Create(Logger)));
    }

    private uint GetNextTrackId()
    {
        uint trackId = 1;
        while (_trackContexts.ContainsKey(trackId))
            trackId++;
        return trackId;
    }

    public void ProcessTrackSample(uint trackID, byte[] sample, int sampleDuration = -1)
    {
        _trackContexts[trackID].Track.ProcessSample(sample, out var processedSample, out var isRandomAccessPoint);

        if (processedSample != null)
            ProcessRawSample(trackID, processedSample, sampleDuration, isRandomAccessPoint);
    }

    public void ProcessRawSample(uint trackID, byte[] sample, int sampleDuration = -1, bool isRandomAccessPoint = true)
    {
        ProcessRawSample(trackID, sample, sampleDuration, isRandomAccessPoint, compositionTimeOffset: 0);
    }

    public void ProcessRawSample(uint trackID, byte[] sample, int sampleDuration, bool isRandomAccessPoint,
        int compositionTimeOffset)
    {
        TrackContext track = _trackContexts[trackID];
        uint currentSampleDuration = sampleDuration < 0 ? (uint)track.Track.DefaultSampleDuration : (uint)sampleDuration;

        ulong nextFragmentTime = track.Track.Timescale * _maxFragmentLengthInMs * (track.FragmentCounts + 1);
        ulong currentFragmentTime = track.EndTime * 1000;

        if (track.SampleSizes.Count > 0 && nextFragmentTime <= currentFragmentTime)
        {
            track.ReadyFragments.Enqueue(CreateNewFragment(track));

            track.CurrentFragments = _storageFactory.Create(Logger);
            track.StartTime = track.EndTime;
            track.FragmentCounts++;
        }

        track.CurrentFragments.Write(sample, 0, sample.Length);
        track.SampleSizes.Add((uint)sample.Length);
        track.SampleDurations.Add(currentSampleDuration);
        track.CompositionOffsets.Add(compositionTimeOffset);
        track.EndTime += currentSampleDuration;

        foreach (var ctx in _trackContexts.Values)
        {
            if (ctx.ReadyFragments.Count == 0)
                return;
        }

        WriteFragment();
    }

    private static MediaFragment CreateNewFragment(TrackContext track)
    {
        var fragment = new MediaFragment(
            track.CurrentFragments,
            track.StartTime,
            track.SampleSizes.ToArray(),
            track.SampleDurations.ToArray(),
            track.CompositionOffsets.ToArray());

        track.SampleSizes.Clear();
        track.SampleDurations.Clear();
        track.CompositionOffsets.Clear();
        return fragment;
    }

    private void WriteFragment(bool isFlushing = false)
    {
        if (_moofSequenceNumber == 1)
        {
            var init = new Container();
            CreateMediaInitialization(init);

            const uint initializationSegmentNumber = 0;
            var stream = _output.GetStream(initializationSegmentNumber);
            init.Write(new IsoStream(stream));
            _output.Flush(stream, initializationSegmentNumber);
        }

        do
        {
            foreach (var track in _trackContexts.Values)
            {
                if (track.Track.HandlerType == HandlerTypes.Video)
                    WriteTrackFragment(isFlushing, track);
            }

            foreach (var track in _trackContexts.Values)
            {
                if (track.Track.HandlerType == HandlerTypes.Sound)
                    WriteTrackFragment(isFlushing, track);
            }

            foreach (var track in _trackContexts.Values)
            {
                if (track.Track.HandlerType != HandlerTypes.Video && track.Track.HandlerType != HandlerTypes.Sound)
                    WriteTrackFragment(isFlushing, track);
            }
        }
        while (isFlushing && _trackContexts.Values.Any(x => x.ReadyFragments.Count > 0 || x.SampleSizes.Count > 0));
    }

    private void WriteTrackFragment(bool isFlushing, TrackContext track)
    {
        MediaFragment fragment;

        if (isFlushing)
        {
            if (track.ReadyFragments.Count > 0)
                fragment = track.ReadyFragments.Dequeue();
            else if (track.SampleSizes.Count > 0)
                fragment = CreateNewFragment(track);
            else
                return;
        }
        else
        {
            fragment = track.ReadyFragments.Dequeue();
        }

        var fmp4 = new Container();
        uint sequenceNumber = _moofSequenceNumber++;

        CreateMediaFragment(fmp4, track.Track, fragment, sequenceNumber);

        var outputStream = _output.GetStream(sequenceNumber);
        fmp4.Write(new IsoStream(outputStream));
        _output.Flush(outputStream, sequenceNumber);

        fragment.Storage.Dispose();
    }

    private void CreateMediaInitialization(Container fmp4)
    {
        var ftyp = new FileTypeBox();
        ftyp.SetParent(fmp4);
        fmp4.Children.Add(ftyp);

        ftyp.MajorBrand = IsoStream.FromFourCC("mp42");
        ftyp.MinorVersion = 1;

        var compatibleBrands = new List<string> { "mp42", "isom" };
        foreach (var track in _trackContexts.Values)
        {
            if (!string.IsNullOrEmpty(track.Track.CompatibleBrand))
                compatibleBrands.Insert(1, track.Track.CompatibleBrand);
        }
        ftyp.CompatibleBrands = compatibleBrands.Distinct().Select(IsoStream.FromFourCC).ToArray();

        var moov = new MovieBox();
        moov.SetParent(fmp4);
        fmp4.Children.Add(moov);

        var mvhd = new MovieHeaderBox();
        mvhd.SetParent(moov);
        moov.Children = new List<Box> { mvhd };
        mvhd.Duration = _durationInMs * MovieTimescale / 1000;
        mvhd.NextTrackID = 0xFFFFFFFF;
        mvhd.Timescale = MovieTimescale;
        mvhd.Reserved0 = new uint[2];
        mvhd.PreDefined = new uint[6];

        foreach (var track in _trackContexts.Values)
        {
            var trak = new TrackBox();
            trak.SetParent(moov);
            trak.Children = new List<Box>();
            moov.Children.Add(trak);

            var tkhd = new TrackHeaderBox();
            tkhd.SetParent(trak);
            trak.Children.Add(tkhd);
            tkhd.TrackID = track.Track.TrackID;
            tkhd.Reserved1 = new uint[2];
            tkhd.Flags = 0x07;
            track.Track.FillTkhdBox(tkhd);
            tkhd.Duration = _durationInMs * MovieTimescale / 1000;

            var mdia = new MediaBox();
            mdia.SetParent(trak);
            trak.Children.Add(mdia);

            var mdhd = new MediaHeaderBox();
            mdhd.SetParent(mdia);
            mdia.Children = new List<Box> { mdhd };
            mdhd.Duration = 0;
            mdhd.Timescale = track.Track.Timescale;
            mdhd.Language = track.Track.Language;

            var hdlr = new HandlerBox();
            hdlr.SetParent(mdia);
            mdia.Children.Add(hdlr);
            hdlr.HandlerType = IsoStream.FromFourCC(track.Track.HandlerType);
            hdlr.Name = new BinaryUTF8String(track.Track.HandlerName);
            hdlr.Reserved = new uint[3];

            var minf = new MediaInformationBox();
            minf.SetParent(mdia);
            mdia.Children.Add(minf);
            minf.Children = new List<Box>();

            switch (track.Track.HandlerType)
            {
                case HandlerTypes.Video:
                {
                    var vmhd = new VideoMediaHeaderBox();
                    vmhd.SetParent(mdia);
                    minf.Children.Add(vmhd);
                    break;
                }
                case HandlerTypes.Sound:
                {
                    var smhd = new SoundMediaHeaderBox();
                    smhd.SetParent(mdia);
                    minf.Children.Add(smhd);
                    break;
                }
                // Текстовые субтитры (tx3g) и хинт-треки своего media header не имеют -
                // для них по спеке пишется nmhd. Так же поступает mov-мьюксер ffmpeg.
                case HandlerTypes.Hint:
                case Tx3gTrack.HANDLER_TYPE:
                {
                    var nmhd = new NullMediaHeaderBox();
                    nmhd.SetParent(mdia);
                    minf.Children.Add(nmhd);
                    break;
                }
                default:
                    throw new NotSupportedException(track.Track.HandlerType);
            }

            var dinf = new DataInformationBox();
            dinf.SetParent(minf);
            minf.Children.Add(dinf);
            dinf.Children = new List<Box>();

            var dref = new DataReferenceBox();
            dref.SetParent(dinf);
            dinf.Children.Add(dref);
            dref.Children = new List<Box>();
            dref.EntryCount = 1;

            var url = new DataEntryUrlBox { Flags = 1 };
            url.SetParent(dref);
            dref.Children.Add(url);

            var stbl = new SampleTableBox();
            stbl.SetParent(minf);
            minf.Children.Add(stbl);
            stbl.Children = new List<Box>();

            var stsd = new SampleDescriptionBox();
            stsd.SetParent(stbl);
            stbl.Children.Add(stsd);
            stsd.Children = new List<Box>();

            var sampleEntryBox = track.Track.CreateSampleEntryBox();
            sampleEntryBox.SetParent(stsd);
            stsd.Children.Add(sampleEntryBox);
            stsd.EntryCount = 1;

            var stsz = new SampleSizeBox();
            stsz.SetParent(stbl);
            stbl.Children.Add(stsz);

            var stsc = new SampleToChunkBox();
            stsc.SetParent(stbl);
            stbl.Children.Add(stsc);

            var stts = new TimeToSampleBox();
            stts.SetParent(stbl);
            stbl.Children.Add(stts);

            var stco = new ChunkOffsetBox();
            stco.SetParent(stbl);
            stbl.Children.Add(stco);
        }

        var mvex = new MovieExtendsBox();
        mvex.SetParent(moov);
        moov.Children.Add(mvex);
        mvex.Children = new List<Box>();

        if (_durationInMs != 0)
        {
            var mehd = new MovieExtendsHeaderBox();
            mehd.SetParent(mvex);
            mvex.Children.Add(mehd);
            mehd.FragmentDuration = _durationInMs * MovieTimescale / 1000;
        }

        foreach (var track in _trackContexts.Values)
        {
            var trex = new TrackExtendsBox();
            trex.SetParent(mvex);
            mvex.Children.Add(trex);

            trex.TrackID = track.Track.TrackID;
            trex.DefaultSampleDescriptionIndex = 1;
            trex.DefaultSampleDuration = 0;
            trex.DefaultSampleSize = 0;
        }
    }

    private static void CreateMediaFragment(Container fmp4, ITrack track, MediaFragment fragment, uint sequenceNumber)
    {
        var moof = new MovieFragmentBox();
        moof.SetParent(fmp4);
        fmp4.Children.Add(moof);
        moof.Children = new List<Box>();

        var mfhd = new MovieFragmentHeaderBox();
        mfhd.SetParent(moof);
        moof.Children.Add(mfhd);
        mfhd.SequenceNumber = sequenceNumber;

        var traf = new TrackFragmentBox();
        traf.SetParent(moof);
        moof.Children.Add(traf);
        traf.Children = new List<Box>();

        var tfhd = new TrackFragmentHeaderBox();
        tfhd.SetParent(traf);
        traf.Children.Add(tfhd);
        tfhd.TrackID = track.TrackID;
        tfhd.DefaultSampleFlags = track.DefaultSampleFlags;
        tfhd.Flags |= 0x20000u;

        bool isVideo = track.HandlerType == HandlerTypes.Video;
        if (isVideo)
            tfhd.Flags |= 0x20;

        var tfdt = new TrackFragmentBaseMediaDecodeTimeBox();
        tfdt.SetParent(traf);
        traf.Children.Add(tfdt);
        tfdt.Version = 1;
        tfdt.BaseMediaDecodeTime = fragment.StartTime;

        var trun = new TrackRunBox();
        trun.SetParent(traf);
        if (isVideo)
        {
            trun.FirstSampleFlags = 0x02000000;
            trun.Version = 1;
            trun.Flags = 0x305u | 0x800u;
        }
        else
        {
            trun.Flags = 0x301;
        }
        trun.DataOffset = 0;

        trun._TrunEntry = new TrunEntry[fragment.SampleSizes.Length];
        for (int k = 0; k < fragment.SampleSizes.Length; k++)
        {
            trun._TrunEntry[k] = new TrunEntry(trun.Version, trun.Flags)
            {
                SampleDuration = fragment.SampleDurations[k],
                SampleSize = fragment.SampleSizes[k],
                SampleCompositionTimeOffset0 = fragment.CompositionOffsets[k]
            };
        }
        trun.SampleCount = (uint)trun._TrunEntry.Length;
        traf.Children.Add(trun);

        ulong offset = (moof.CalculateSize() >> 3) + 8;
        trun.DataOffset = (int)offset;

        var mdat = new MediaDataBox();
        mdat.SetParent(fmp4);
        fmp4.Children.Add(mdat);
        mdat.Data = new StreamMarker(0, fragment.Storage.GetLength(), new IsoStream(fragment.Storage));
    }

    public void FinalizeMedia()
    {
        if (_trackContexts.Values.Any(x => x.CurrentFragments.GetLength() > 0))
            WriteFragment(true);
    }
}
