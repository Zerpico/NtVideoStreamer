using System.Diagnostics;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Sources.Generator;

/// <summary>
/// Real-time генератор закодированного видео, имитируя live-источник
/// Генерирует сырые YUV-кадры через FrameGenerator, паузы по fps (Stopwatch + Thread.Sleep + SpinWait)
///
/// </summary>
public sealed class VideoRealTimeGenerator : IDisposable
{
    private static readonly VideoFormat YuvFormat = VideoFormat.Raw(FramePixelFormat.YUV420P);

    private readonly FrameGeneratorType _pattern;
    private readonly IVideoEncoder _encoder;
    private readonly int _width;
    private readonly int _height;
    private readonly double _fps;
    private readonly byte[] _yuvBuffer;
    private readonly Stopwatch _stopwatch;
    private long _frameIndex;
    private double _nextFrameTime;
    private readonly object _lock = new();
    private readonly ILogger? _logger;

    public VideoRealTimeGenerator(IVideoEncoder encoder, FrameGeneratorType pattern, ILogger? logger = null)
    {
        _encoder = encoder;
        _pattern = pattern;
        _logger = logger;
        _width = encoder.Width;
        _height = encoder.Height;
        _fps = encoder.Fps;
        _yuvBuffer = new byte[_width * _height * 3 / 2];

        _stopwatch = new Stopwatch();
        _nextFrameTime = 0;
    }

    /// <summary>
    /// Отдаёт следующий закодированный пакет с real-time задержкой: кадр рисуется и
    /// кодируется сразу, потом поток ждёт до момента презентации следующего кадра
    /// </summary>
    public PooledMediaPacket? GetNextPacket()
    {
        lock (_lock)
        {
            if (_frameIndex == 0)
            {
                _stopwatch.Start();
                _nextFrameTime = _stopwatch.Elapsed.TotalSeconds;
            }

            GenerateFrame();
            var timestamp = TimeSpan.FromTicks((long)(_frameIndex * TimeSpan.TicksPerSecond / _fps));
            PooledMediaPacket? encodedData = _encoder.Encode(
                new CapturedFrame(_width, _height, YuvFormat, 0, _yuvBuffer, timestamp));

            _frameIndex++;

            _nextFrameTime += 1.0 / _fps;

            var currentTime = _stopwatch.Elapsed.TotalSeconds;
            var timeToNextFrame = _nextFrameTime - currentTime;

            if (timeToNextFrame > 0)
            {
                if (timeToNextFrame > 0.002)
                {
                    Thread.Sleep((int)((timeToNextFrame - 0.001) * 1000));
                }

                while (_stopwatch.Elapsed.TotalSeconds < _nextFrameTime)
                {
                    Thread.SpinWait(1);
                }
            }
            else if (timeToNextFrame < -0.01)
            {
                _nextFrameTime = currentTime;
                //  _logger?.LogWarning("Encoding took too long, behind by {D:F2}ms", -timeToNextFrame * 1000);
            }

            return encodedData;
        }
    }

    /// <summary>Рисует текущий YUV-кадр выбранным паттерном</summary>
    private void GenerateFrame()
    {
        switch (_pattern)
        {
            case FrameGeneratorType.TvTest:
                Codec.Encoder.FrameGenerator.GenerateTvTestYuvFrame(_yuvBuffer, _width,
                    _height);
                break;
            case FrameGeneratorType.MovingBall:
                Codec.Encoder.FrameGenerator.GenerateMovingBallYuvFrame(_yuvBuffer, (int)_frameIndex,
                    _width, _height);
                break;
            case FrameGeneratorType.ScrollingBars:
                Codec.Encoder.FrameGenerator.GenerateScrollingBarsYuvFrame(_yuvBuffer, (int)_frameIndex,
                    _width, _height);
                break;
            case FrameGeneratorType.Checkerboard:
                Codec.Encoder.FrameGenerator.GenerateCheckerboardYuvFrame(_yuvBuffer, _width,
                    _height);
                break;
            default:
                Codec.Encoder.FrameGenerator.GenerateBoxYuvFrame(_yuvBuffer, (int)_frameIndex,
                    _width, _height);
                break;
        }
    }

    /// <summary>Сбрасывает генератор (начинает с нулевого времени)</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _frameIndex = 0;
            _stopwatch.Reset();
            _nextFrameTime = 0;
            _encoder.Reset();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _encoder.Dispose();
        }
    }
}
