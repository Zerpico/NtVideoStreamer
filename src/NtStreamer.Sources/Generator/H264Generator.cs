using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using static FFmpeg.AutoGen.ffmpeg;

namespace NtStreamer.Sources.Generator
{
    public unsafe class H264RealTimeGenerator : IDisposable
    {
        private readonly int _width;
        private readonly int _height;
        private readonly int _fps;
        private readonly AVCodec* _codec;
        private readonly AVCodecContext* _codecContext;
        private readonly AVFrame* _frame;
        private readonly AVPacket* _packet;
        private readonly Stopwatch _stopwatch;
        private long _frameIndex;
        private double _nextFrameTime;
        private readonly object _lock = new object();

        public H264RealTimeGenerator(int width, int height, int fps)
        {
            _width = width;
            _height = height;
            _fps = fps;

            // Находим кодировщик libx264
            _codec = avcodec_find_encoder(AVCodecID.AV_CODEC_ID_H264);
            if (_codec == null)
                throw new Exception("Encoder h264 not found");

            // Создаем контекст кодировщика
            _codecContext = avcodec_alloc_context3(_codec);
            if (_codecContext == null)
                throw new Exception("Could not allocate codec context");

            // Настраиваем параметры кодировщика
            _codecContext->width = _width;
            _codecContext->height = _height;
            _codecContext->pix_fmt = AVPixelFormat.AV_PIX_FMT_YUV420P;
            _codecContext->time_base = new AVRational { num = 1, den = _fps };
            _codecContext->framerate = new AVRational { num = _fps, den = 1 };

            // Дополнительные настройки для low-latency
            _codecContext->gop_size = _fps; // GOP размер в секунду
            _codecContext->max_b_frames = 0; // Без B-кадров для минимальной задержки
            var encOpts = new Dictionary<string, string>()
            {
                ["profile"] = "baseline",
                ["preset"] = "fast",
                ["tune"] = "zerolatency"
            };

            AVDictionary* opts = null;
            var optsPtr = &opts;
            foreach (var opt in encOpts)
                ffmpeg.av_dict_set(optsPtr, opt.Key, opt.Value, 0);

            // Открываем кодировщик
            if (avcodec_open2(_codecContext, _codec, optsPtr) < 0)
                throw new Exception("Could not open codec");

            // Создаем фрейм
            _frame = av_frame_alloc();
            if (_frame == null)
                throw new Exception("Could not allocate frame");

            _frame->format = (int)_codecContext->pix_fmt;
            _frame->width = _width;
            _frame->height = _height;

            if (av_frame_get_buffer(_frame, 32) < 0)
                throw new Exception("Could not allocate frame buffer");

            // Создаем пакет
            _packet = av_packet_alloc();
            if (_packet == null)
                throw new Exception("Could not allocate packet");

            _stopwatch = new Stopwatch();
            _nextFrameTime = 0;
        }

        /// <summary> Генерирует YUV кадр (аналогично вашему методу) </summary>
        private void GenerateYuvFrame(int index)
        {
            if (av_frame_make_writable(_frame) < 0)
                throw new Exception("Frame is not writable");

            byte* yPlane = _frame->data[0];
            byte* cbPlane = _frame->data[1];
            byte* crPlane = _frame->data[2];

            int yLinesize = _frame->linesize[0];
            int cbLinesize = _frame->linesize[1];
            int crLinesize = _frame->linesize[2];

            // Генерация Y плоскости
            for (int y = 0; y < _height; y++)
            {
                for (int x = 0; x < _width; x++)
                {
                    yPlane[y * yLinesize + x] = (byte)((x + y + index * 3) % 256);
                }
            }

            // Генерация Cb и Cr плоскостей
            for (int y = 0; y < _height / 2; y++)
            {
                for (int x = 0; x < _width / 2; x++)
                {
                    cbPlane[y * cbLinesize + x] = (byte)(128 + (y + index * 2) % 128);
                    crPlane[y * crLinesize + x] = (byte)(64 + (x + index * 5) % 192);
                }
            }
        }

        /// <summary> Устанавливает PTS для фрейма </summary>
        private void SetFramePts()
        {
            _frame->pts = _frameIndex;
        }

        /// <summary> Отправляет фрейм в кодировщик и получает закодированные пакеты </summary>
        private bool EncodeFrame([NotNullWhen(true)] out PooledMediaPacket? encodedData)
        {
            encodedData = null;

            // Отправляем фрейм в кодировщик
            int ret = avcodec_send_frame(_codecContext, _frame);
            if (ret < 0)
                throw new Exception($"Error sending frame to encoder: {ret}");

            // Получаем закодированные пакеты
            while (ret >= 0)
            {
                ret = avcodec_receive_packet(_codecContext, _packet);
                if (ret == AVERROR(ffmpeg.EAGAIN) || ret == AVERROR(ffmpeg.AVERROR_EOF))
                {
                    return false;
                }
                else if (ret < 0)
                {
                    throw new Exception($"Error receiving packet from encoder: {ret}");
                }

                // Копируем данные пакета 
                encodedData = PooledMediaPacket.Create(new ReadOnlySpan<byte>(_packet->data, _packet->size), CodecType.H264, 0, GetTicksFromPacket(_packet->pts), (_packet->flags & ffmpeg.AV_PKT_FLAG_KEY) > 0);
                av_packet_unref(_packet);
                return true;
            }

            return false;
        }

        private long GetTicksFromPacket(long pts)
        {
            var timebase = ffmpeg.av_q2d(_codecContext->time_base);
            return (long)(timebase * TimeSpan.TicksPerSecond * pts);
        }

        /// <summary> Получает следующий закодированный пакет с соблюдением real-time задержки </summary>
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

                // Генерируем и кодируем кадр (это занимает некоторое время)
                GenerateYuvFrame((int)_frameIndex);
                SetFramePts();

                bool hasData = EncodeFrame(out var encodedData);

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

                return hasData ? encodedData : null;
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
                avcodec_flush_buffers(_codecContext);
            }
        }

        /// <summary> Получает последний пакет </summary>
        public Span<byte> Flush()
        {
            lock (_lock)
            {
                // Отправляем null фрейм для флаша
                int ret = avcodec_send_frame(_codecContext, null);
                if (ret < 0)
                    return Span<byte>.Empty;

                ret = avcodec_receive_packet(_codecContext, _packet);
                if (ret == 0)
                {
                    byte[] managedArray = new byte[_packet->size];
                    Marshal.Copy((IntPtr)_packet->data, managedArray, 0, _packet->size);
                    av_packet_unref(_packet);
                    return new Span<byte>(managedArray);
                }

                return Span<byte>.Empty;
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_codecContext != null)
                {
                    avcodec_close(_codecContext);
                    fixed (AVCodecContext** codecContextPtr = &_codecContext)
                        avcodec_free_context(codecContextPtr);
                }

                if (_frame != null)
                    fixed (AVFrame** framePtr = &_frame)
                        av_frame_free(framePtr);

                if (_packet != null)
                    fixed (AVPacket** packetPtr = &_packet)
                        av_packet_free(packetPtr);
            }
        }
    }
}

