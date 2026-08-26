using FFmpeg.AutoGen;
using NtStreamer.Codec.Types;
using System.Runtime.InteropServices;

namespace NtStreamer.Codec.Transcoder.Types;

/// <summary> Wrapper of <see cref="AVDictionary"/>. Used for applying codec and container options. </summary>
public sealed unsafe class FFDictionary : UnsafeWrapper<AVDictionary>
{
    private readonly bool _requireDisposing;

    public FFDictionary(bool dispose = true)
        : base(null)
    {
        _requireDisposing = dispose;
    }

    public FFDictionary(Dictionary<string, string> dictionary, bool dispose = true)
        : base(null)
    {
        Copy(dictionary);
        _requireDisposing = dispose;
    }

    public int Count => Pointer == null ? 0 : ffmpeg.av_dict_count(Pointer);

    public string this[string key]
    {
        get => Get(key);
        set => Set(key, value);
    }

    public static implicit operator AVDictionary*(FFDictionary dictionary) => dictionary.Pointer;

    public string Get(string key, bool matchCase = true)
    {
        var ptr = ffmpeg.av_dict_get(Pointer, key, null, matchCase ? ffmpeg.AV_DICT_MATCH_CASE : 0);
        return ptr != null ? (Marshal.PtrToStringUTF8((nint)ptr->value) ?? string.Empty) : string.Empty;
    }

    public void Set(string key, string value)
    {
        var ptr = Pointer;
        ffmpeg.av_dict_set(&ptr, key, value, 0);
        UpdatePointer(ptr);
    }

    public void Copy(Dictionary<string, string> dictionary)
    {
        foreach (var item in dictionary)
            this[item.Key] = item.Value;
    }

    /// <summary> Updates the wrapped pointer (avcodec_open2 may reallocate the dictionary). </summary>
    public void Update(AVDictionary* pointer) => UpdatePointer(pointer);

    protected override void OnDisposing()
    {
        var ptr = Pointer;
        if (_requireDisposing && ptr != null && ffmpeg.av_dict_count(ptr) > 0)
        {
            ffmpeg.av_dict_free(&ptr);
            UpdatePointer(ptr);
        }
    }
}
