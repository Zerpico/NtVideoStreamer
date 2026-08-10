using System.Diagnostics;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;

namespace NtStreamer.Sources.Generator
{
    /// <summary>
    /// Real-time генератор закодированного H.264 потока.
    ///
    /// Сам не работает с FFmpeg: контекст кодера, кадр и пакет живут в
    /// <see cref="MediaEncoder"/> (проект NtStreamer.Codec), а сырые YUV-кадры
    /// рисует <see cref="FrameGenerator"/>. Здесь остаётся только pacing по FPS:
    /// генератор спит до нужного PTS (Stopwatch + Thread.Sleep + SpinWait),
    /// имитируя live-источник.
    /// </summary>
    public sealed class H264RealTimeGenerator : IDisposable
    {
        private readonly FrameGeneratorType _pattern;
        private readonly IMediaEncoder _encoder;
        private readonly VideoEncoderConfig _videoEncoderConfig;
        private readonly byte[] _yuvBuffer;
        private readonly Stopwatch _stopwatch;
        private long _frameIndex;
        private double _nextFrameTime;
        private readonly object _lock = new object();

        public H264RealTimeGenerator(IMediaEncoder encoder, FrameGeneratorType pattern)
        {
            _encoder = encoder;
            _pattern = pattern;
            if (encoder.EncoderConfig is not VideoEncoderConfig vc)
                throw new ArgumentException("EncoderConfig is not VideoEncoderConfig", nameof(encoder.EncoderConfig));

            _videoEncoderConfig = vc;
            // Упакованный planar YUV420P (без stride-паддинга): Y + U + V.
            _yuvBuffer = new byte[_videoEncoderConfig.Width * _videoEncoderConfig.Height * 3 / 2];

            _stopwatch = new Stopwatch();
            _nextFrameTime = 0;
        }

        /// <summary>
        /// Получает следующий закодированный пакет с соблюдением real-time задержки.
        /// Генерация кадра и его кодирование происходят мгновенно, после чего
        /// поток ждёт до момента презентации следующего кадра.
        /// </summary>
        public PooledMediaPacket? GetNextPacket()
        {
            lock (_lock)
            {
                // Инициализация таймера при первом вызове
                if (_frameIndex == 0)
                {
                    _stopwatch.Start();
                    _nextFrameTime = _stopwatch.Elapsed.TotalSeconds;
                }

                // Рисуем YUV-кадр и отдаём его в кодер (занимает некоторое время)
                GenerateFrame();
                PooledMediaPacket? encodedData = _encoder.EncodeFrame(_yuvBuffer, _frameIndex);

                _frameIndex++;

                // Вычисляем время, которое должно пройти до следующего кадра
                _nextFrameTime += 1.0 / _videoEncoderConfig.Fps;

                // Замеряем текущее время ПОСЛЕ кодирования
                double currentTime = _stopwatch.Elapsed.TotalSeconds;
                double timeToNextFrame = _nextFrameTime - currentTime;

                // Если мы закончили кодирование раньше, чем нужно для следующего кадра - ждем
                if (timeToNextFrame > 0)
                {
                    // Для точного сна используем комбинацию Thread.Sleep и busy-wait
                    if (timeToNextFrame > 0.002) // Если ждать больше 2мс
                    {
                        // Вычитаем небольшой запас для компенсации погрешности Sleep
                        Thread.Sleep((int)((timeToNextFrame - 0.001) * 1000));
                    }

                    // Добиваем оставшееся время busy-wait'ом для высокой точности
                    while (_stopwatch.Elapsed.TotalSeconds < _nextFrameTime)
                    {
                        Thread.SpinWait(1);
                    }
                }
                else if (timeToNextFrame < -0.01)
                {
                    // Если сильно отстаем (больше 10мс), корректируем следующий кадр
                    // Это может случиться если кодирование занимает больше времени чем интервал кадров
                    _nextFrameTime = currentTime;
                    Console.WriteLine($"Warning: Encoding took too long, behind by {(-timeToNextFrame * 1000):F2}ms");
                }

                return encodedData;
            }
        }

        /// <summary> Рисует текущий YUV-кадр выбранным паттерном. </summary>
        private void GenerateFrame()
        {
            switch (_pattern)
            {
                case FrameGeneratorType.TvTest:
                    Codec.Encoder.FrameGenerator.GenerateTvTestYuvFrame(_yuvBuffer, _videoEncoderConfig.Width, _videoEncoderConfig.Height);
                    break;
                case FrameGeneratorType.MovingBall:
                    Codec.Encoder.FrameGenerator.GenerateMovingBallYuvFrame(_yuvBuffer, (int)_frameIndex, _videoEncoderConfig.Width, _videoEncoderConfig.Height);
                    break;
                case FrameGeneratorType.ScrollingBars:
                    Codec.Encoder.FrameGenerator.GenerateScrollingBarsYuvFrame(_yuvBuffer, (int)_frameIndex, _videoEncoderConfig.Width, _videoEncoderConfig.Height);
                    break;
                case FrameGeneratorType.Checkerboard:
                    Codec.Encoder.FrameGenerator.GenerateCheckerboardYuvFrame(_yuvBuffer, _videoEncoderConfig.Width, _videoEncoderConfig.Height);
                    break;
                default:
                    Codec.Encoder.FrameGenerator.GenerateBoxYuvFrame(_yuvBuffer, (int)_frameIndex, _videoEncoderConfig.Width, _videoEncoderConfig.Height);
                    break;
            }
        }

        /// <summary> Сбрасывает генератор (начинает с нулевого времени) </summary>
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
}
