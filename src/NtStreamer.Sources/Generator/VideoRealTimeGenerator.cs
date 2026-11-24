using System.Diagnostics;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;

namespace NtStreamer.Sources.Generator;

/// <summary>
/// Real-time генератор закодированного видео, имитируя live-источник
/// Генерирует сырые YUV-кадры через FrameGenerator, паузы по fps (Stopwatch + Thread.Sleep + SpinWait)
///
/// </summary>
public sealed class VideoRealTimeGenerator : IDisposable
{
    private readonly FrameGeneratorType _pattern;
    private readonly IMediaEncoder _encoder;
    private readonly VideoEncoderConfig _videoEncoderConfig;
    private readonly byte[] _yuvBuffer;
    private readonly Stopwatch _stopwatch;
    private long _frameIndex;
    private double _nextFrameTime;
    private readonly object _lock = new();
    private readonly ILogger? _logger;

    public VideoRealTimeGenerator(IMediaEncoder encoder, FrameGeneratorType pattern, ILogger? logger = null)
    {
        _encoder = encoder;
        _pattern = pattern;
        _logger = logger;
        if (encoder.EncoderConfig is not VideoEncoderConfig vc)
        {
            throw new ArgumentException("EncoderConfig is not VideoEncoderConfig", nameof(encoder.EncoderConfig));
        }

        _videoEncoderConfig = vc;
        _yuvBuffer = new byte[_videoEncoderConfig.Width * _videoEncoderConfig.Height * 3 / 2];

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
            // EncodeFrame ждёт timestamp в тиках TimeSpan, а не номер кадра.
            var ptsTicks = (long)(_frameIndex * TimeSpan.TicksPerSecond / _videoEncoderConfig.Fps);
            PooledMediaPacket? encodedData = _encoder.EncodeFrame(_yuvBuffer, ptsTicks);

            _frameIndex++;

            _nextFrameTime += 1.0 / _videoEncoderConfig.Fps;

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
                Codec.Encoder.FrameGenerator.GenerateTvTestYuvFrame(_yuvBuffer, _videoEncoderConfig.Width,
                    _videoEncoderConfig.Height);
                break;
            case FrameGeneratorType.MovingBall:
                Codec.Encoder.FrameGenerator.GenerateMovingBallYuvFrame(_yuvBuffer, (int)_frameIndex,
                    _videoEncoderConfig.Width, _videoEncoderConfig.Height);
                break;
            case FrameGeneratorType.ScrollingBars:
                Codec.Encoder.FrameGenerator.GenerateScrollingBarsYuvFrame(_yuvBuffer, (int)_frameIndex,
                    _videoEncoderConfig.Width, _videoEncoderConfig.Height);
                break;
            case FrameGeneratorType.Checkerboard:
                Codec.Encoder.FrameGenerator.GenerateCheckerboardYuvFrame(_yuvBuffer, _videoEncoderConfig.Width,
                    _videoEncoderConfig.Height);
                break;
            default:
                Codec.Encoder.FrameGenerator.GenerateBoxYuvFrame(_yuvBuffer, (int)_frameIndex,
                    _videoEncoderConfig.Width, _videoEncoderConfig.Height);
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
