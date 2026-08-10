using System.Diagnostics;
using NtStreamer.Codec.Encoder;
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
        private readonly int _width;
        private readonly int _height;
        private readonly int _fps;
        private readonly FrameGeneratorType _pattern;
        private readonly MediaEncoder _encoder;
        private readonly byte[] _yuvBuffer;
        private readonly Stopwatch _stopwatch;
        private long _frameIndex;
        private double _nextFrameTime;
        private readonly object _lock = new object();

        public H264RealTimeGenerator(int width, int height, int fps,
            FrameGeneratorType pattern = FrameGeneratorType.Box)
        {
            if (fps <= 0)
                throw new ArgumentOutOfRangeException(nameof(fps));

            _width = width;
            _height = height;
            _fps = fps;
            _pattern = pattern;

            // Кодированием занимается NtStreamer.Codec; globalHeader=false —
            // SPS/PPS остаются inband, чтобы их мог подхватить MediaChannel/H264Track.
            _encoder = EncoderBuilder.CreateVideoEncoder(CodecType.H264, width, height, fps, globalHeader: false);

            // Упакованный planar YUV420P (без stride-паддинга): Y + U + V.
            _yuvBuffer = new byte[width * height + (width / 2) * (height / 2) * 2];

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
                _nextFrameTime += 1.0 / _fps;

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
                    FrameGenerator.GenerateTvTestYuvFrame(_yuvBuffer, _width, _height);
                    break;
                case FrameGeneratorType.MovingBall:
                    FrameGenerator.GenerateMovingBallYuvFrame(_yuvBuffer, (int)_frameIndex, _width, _height);
                    break;
                default:
                    FrameGenerator.GenerateBoxYuvFrame(_yuvBuffer, (int)_frameIndex, _width, _height);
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
