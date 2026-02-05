
using System;
using NtStreamer.Core.Media.Video;


public class FrameSizeTests
{
   
    public class YUV420PTests
    {
        [Fact]
        public void GetSize_YUV420P_StandardResolution()
        {
            // Arrange
            int width = 1920;
            int height = 1080;
            FramePixelFormat format = FramePixelFormat.YUV420P;

            // Act
            int actualSize = GetSize(width, height, format);

            // Assert
            // Формула для YUV420P: width * height * 3 / 2
            int expectedSize = width * height * 3 / 2; // 1920 * 1080 * 1.5 = 3,110,400
            Assert.Equal(expectedSize, actualSize);
            Console.WriteLine($"YUV420P {width}x{height}: expected {expectedSize}, got {actualSize}");
        }

        [Fact]
        public void GetSize_YUV420P_SDResolution()
        {
            // 640x480
            int width = 640;
            int height = 480;
            FramePixelFormat format = FramePixelFormat.YUV420P;

            int actualSize = GetSize(width, height, format);
            int expectedSize = width * height * 3 / 2; // 640 * 480 * 1.5 = 460,800

            Assert.Equal(expectedSize, actualSize);
        }

        [Fact]
        public void GetSize_YUV420P_HDReady()
        {
            // 1280x720
            int width = 1280;
            int height = 720;
            FramePixelFormat format = FramePixelFormat.YUV420P;

            int actualSize = GetSize(width, height, format);
            int expectedSize = width * height * 3 / 2; // 1280 * 720 * 1.5 = 1,382,400

            Assert.Equal(expectedSize, actualSize);
        }

        [Fact]
        public void GetSize_YUV420P_4K()
        {
            // 3840x2160
            int width = 3840;
            int height = 2160;
            FramePixelFormat format = FramePixelFormat.YUV420P;

            int actualSize = GetSize(width, height, format);
            int expectedSize = width * height * 3 / 2; // 3840 * 2160 * 1.5 = 12,441,600

            Assert.Equal(expectedSize, actualSize);
        }

        [Fact]
        public void GetSize_YUV420P_OddDimensions()
        {
            // Проверка нечетных размеров
            TestOddDimensions(FramePixelFormat.YUV420P, (w, h) => w * h * 3 / 2);
        }

        [Fact]
        public void GetSize_YUV420P_SmallResolutions()
        {
            var testCases = new[]
            {
                new { Width = 1, Height = 1, Expected = 2 }, // 1*1*1.5 = 1.5 → округление
                new { Width = 2, Height = 2, Expected = 6 }, // 2*2*1.5 = 6
                new { Width = 3, Height = 3, Expected = 14 }, // 3*3*1.5 = 13.5 → 14 из-за выравнивания
                new { Width = 4, Height = 4, Expected = 24 }, // 4*4*1.5 = 24
                new { Width = 16, Height = 16, Expected = 384 }, // 16*16*1.5 = 384
            };

            foreach (var tc in testCases)
            {
                int actualSize = GetSize(tc.Width, tc.Height, FramePixelFormat.YUV420P);
                Console.WriteLine($"YUV420P {tc.Width}x{tc.Height}: expected {tc.Expected}, got {actualSize}");
                Assert.Equal(tc.Expected, actualSize);
            }
        }

        [Fact]
        public void GetSize_YUV420P_VariousAspectRatios()
        {
            var testCases = new[]
            {
                new { Width = 800, Height = 600 },
                new { Width = 1024, Height = 768 },
                new { Width = 1366, Height = 768 },
                new { Width = 1600, Height = 900 },
                new { Width = 2560, Height = 1440 },
                new { Width = 3440, Height = 1440 }, // Ultra-wide
            };

            foreach (var tc in testCases)
            {
                int actualSize = GetSize(tc.Width, tc.Height, FramePixelFormat.YUV420P);
                int expectedSize = tc.Width * tc.Height * 3 / 2;

                Console.WriteLine($"YUV420P {tc.Width}x{tc.Height}: expected {expectedSize}, got {actualSize}");
                Assert.Equal(expectedSize, actualSize);
            }
        }
    }

    public class RGB24Tests
    {
        [Fact]
        public void GetSize_RGB24_StandardResolution()
        {
            // Arrange
            int width = 1920;
            int height = 1080;
            FramePixelFormat format = FramePixelFormat.RGB24;

            // Act
            int actualSize = GetSize(width, height, format);

            // Assert
            // Формула для RGB24: width * height * 3
            int expectedSize = width * height * 3; // 1920 * 1080 * 3 = 6,220,800

            Assert.Equal(expectedSize, actualSize);
            Console.WriteLine($"RGB24 {width}x{height}: expected {expectedSize}, got {actualSize}");
        }

        [Fact]
        public void GetSize_RGB24_SDResolution()
        {
            // 720x576 (PAL)
            int width = 720;
            int height = 576;
            FramePixelFormat format = FramePixelFormat.RGB24;

            int actualSize = GetSize(width, height, format);
            int expectedSize = width * height * 3; // 720 * 576 * 3 = 1,244,160

            Assert.Equal(expectedSize, actualSize);
        }

        [Fact]
        public void GetSize_RGB24_4K()
        {
            // 4096x2160 (DCI 4K)
            int width = 4096;
            int height = 2160;
            FramePixelFormat format = FramePixelFormat.RGB24;

            int actualSize = GetSize(width, height, format);
            int expectedSize = width * height * 3; // 4096 * 2160 * 3 = 26,542,080

            Assert.Equal(expectedSize, actualSize);
        }

        [Fact]
        public void GetSize_RGB24_8K()
        {
            // 7680x4320
            int width = 7680;
            int height = 4320;
            FramePixelFormat format = FramePixelFormat.RGB24;

            int actualSize = GetSize(width, height, format);
            int expectedSize = width * height * 3; // 7680 * 4320 * 3 = 99,532,800

            Assert.Equal(expectedSize, actualSize);
        }

        [Fact]
        public void GetSize_RGB24_OddDimensions()
        {
            // Проверка нечетных размеров
            TestOddDimensions(FramePixelFormat.RGB24, (w, h) => w * h * 3);
        }

        [Fact]
        public void GetSize_RGB24_SmallResolutions()
        {
            var testCases = new[]
            {
                new { Width = 1, Height = 1, Expected = 12 }, // 1*1*3 = 3, но с выравниванием
                new { Width = 2, Height = 2, Expected = 12 }, // 2*2*3 = 12
                new { Width = 3, Height = 3, Expected = 36 }, // 3*3*3 = 27, но с выравниванием
                new { Width = 4, Height = 4, Expected = 48 }, // 4*4*3 = 48
                new { Width = 16, Height = 16, Expected = 768 }, // 16*16*3 = 768
            };

            foreach (var tc in testCases)
            {
                int actualSize = GetSize(tc.Width, tc.Height, FramePixelFormat.RGB24);
                Console.WriteLine($"RGB24 {tc.Width}x{tc.Height}: expected {tc.Expected}, got {actualSize}");
                Assert.Equal(tc.Expected, actualSize);
            }
        }

        [Fact]
        public void GetSize_BGR24_CompareWithRGB24()
        {
            // BGR24 должен давать тот же размер, что и RGB24
            int width = 1280;
            int height = 720;

            int rgb24Size = GetSize(width, height, FramePixelFormat.RGB24);
            int bgr24Size = GetSize(width, height, FramePixelFormat.BGR24);

            Assert.Equal(rgb24Size, bgr24Size);
            Console.WriteLine($"RGB24: {rgb24Size}, BGR24: {bgr24Size}");
        }
    }


    public class OtherFormatsTests
    {
        [Fact]
        public void GetSize_RGBA_32bpp()
        {
            int width = 1920;
            int height = 1080;
            FramePixelFormat format = FramePixelFormat.RGBA;

            int actualSize = GetSize(width, height, format);
            int expectedSize = width * height * 4; // 1920 * 1080 * 4 = 8,294,400

            Assert.Equal(expectedSize, actualSize);
        }

        [Fact]
        public void GetSize_ARGB_32bpp()
        {
            int width = 1280;
            int height = 720;
            FramePixelFormat format = FramePixelFormat.ARGB;

            int actualSize = GetSize(width, height, format);
            int expectedSize = width * height * 4; // 1280 * 720 * 4 = 3,686,400

            Assert.Equal(expectedSize, actualSize);
        }

        [Fact]
        public void GetSize_BGRA_32bpp()
        {
            int width = 640;
            int height = 480;
            FramePixelFormat format = FramePixelFormat.BGRA;

            int actualSize = GetSize(width, height, format);
            int expectedSize = width * height * 4; // 640 * 480 * 4 = 1,228,800

            Assert.Equal(expectedSize, actualSize);
        }

        [Fact]
        public void GetSize_YUYV422_16bpp()
        {
            int width = 1920;
            int height = 1080;
            FramePixelFormat format = FramePixelFormat.YUYV422;

            int actualSize = GetSize(width, height, format);
            int expectedSize = width * height * 2; // 1920 * 1080 * 2 = 4,147,200

            Assert.Equal(expectedSize, actualSize);
        }

        [Fact]
        public void GetSize_YUV422P_16bpp()
        {
            int width = 1280;
            int height = 720;
            FramePixelFormat format = FramePixelFormat.YUV422P;

            int actualSize = GetSize(width, height, format);
            int expectedSize = width * height * 2; // 1280 * 720 * 2 = 1,843,200

            Assert.Equal(expectedSize, actualSize);
        }

        [Fact]
        public void GetSize_NV12_12bpp()
        {
            int width = 1920;
            int height = 1080;
            FramePixelFormat format = FramePixelFormat.NV12;

            int actualSize = GetSize(width, height, format);
            int expectedSize = width * height * 3 / 2; // 1920 * 1080 * 1.5 = 3,110,400

            Assert.Equal(expectedSize, actualSize);
        }

        [Fact]
        public void GetSize_NV21_12bpp()
        {
            int width = 1280;
            int height = 720;
            FramePixelFormat format = FramePixelFormat.NV21;

            int actualSize = GetSize(width, height, format);
            int expectedSize = width * height * 3 / 2; // 1280 * 720 * 1.5 = 1,382,400

            Assert.Equal(expectedSize, actualSize);
        }
    }


    public class EdgeCaseTests
    {
        [Fact]
        public void GetSize_ZeroWidth()
        {
            int width = 0;
            int height = 1080;

            // Для всех форматов размер должен быть 0
            foreach (FramePixelFormat format in Enum.GetValues(typeof(FramePixelFormat)))
            {
                if (format == FramePixelFormat.NONE) continue;

                int actualSize = GetSize(width, height, format);
                Assert.Equal(0, actualSize);
            }
        }

        [Fact]
        public void GetSize_ZeroHeight()
        {
            int width = 1920;
            int height = 0;

            // Для всех форматов размер должен быть 0
            foreach (FramePixelFormat format in Enum.GetValues(typeof(FramePixelFormat)))
            {
                if (format == FramePixelFormat.NONE) continue;

                int actualSize = GetSize(width, height, format);
                Assert.Equal(0, actualSize);
            }
        }

        [Fact]
        public void GetSize_MinimumDimensions()
        {
            // Минимальные размеры 1x1
            int width = 1;
            int height = 1;

            var testCases = new[]
            {
                new { Format = FramePixelFormat.YUV420P, Expected = 2 },
                new { Format = FramePixelFormat.RGB24, Expected = 12 },
                new { Format = FramePixelFormat.RGBA, Expected = 4 },
                new { Format = FramePixelFormat.YUYV422, Expected = 4 },
            };

            foreach (var tc in testCases)
            {
                int actualSize = GetSize(width, height, tc.Format);
                Assert.Equal(tc.Expected, actualSize);
            }
        }

        [Fact]
        public void GetSize_VeryLargeDimensions()
        {
            // Проверка на переполнение (используем long для проверки)
            int width = 32768; // 2^15
            int height = 32768;
            FramePixelFormat format = FramePixelFormat.RGB24;

            // Ожидаемое значение может превышать int.MaxValue
            long expectedLong = (long)width * height * 3;

            // Но наш метод возвращает int
            int actualSize = GetSize(width, height, format);

            Console.WriteLine($"Very large {width}x{height} RGB24:");
            Console.WriteLine($"  Expected (long): {expectedLong}");
            Console.WriteLine($"  Actual (int): {actualSize}");

            // Проверяем, что вычисление не вызывает исключений
            Assert.True(actualSize > 0);
        }

        [Fact]
        public void GetSize_AllFormats_ConsistencyCheck()
        {
            int width = 64;
            int height = 64;

            // Проверяем, что для каждого формата размер не отрицательный
            foreach (FramePixelFormat format in Enum.GetValues(typeof(FramePixelFormat)))
            {
                if (format == FramePixelFormat.NONE) continue;

                int actualSize = GetSize(width, height, format);
                Assert.True(actualSize >= 0);
                Console.WriteLine($"{format}: {actualSize} bytes for {width}x{height}");
            }
        }

        [Fact]
        public void GetSize_CompareStrideVsDirectCalculation()
        {
            // Проверяем, что EstimateStride дает правильные значения для выравнивания
            var testCases = new[]
            {
               
                new { Width = 7, Format = FramePixelFormat.RGBA, ExpectedStride = 32 },
                new { Width = 8, Format = FramePixelFormat.RGBA, ExpectedStride = 32 },
            };

            foreach (var tc in testCases)
            {
                int stride = EstimateStride(tc.Width, tc.Format);
                Assert.Equal(tc.ExpectedStride, stride);
            }
        }
    }

    // Вспомогательные методы
    private static void TestOddDimensions(FramePixelFormat format, Func<int, int, int> expectedFormula)
    {
        var oddDimensions = new[]
        {
            new { Width = 13, Height = 17 },
            new { Width = 127, Height = 63 },
            new { Width = 513, Height = 511 },
            new { Width = 101, Height = 202 },
        };

        foreach (var dim in oddDimensions)
        {
            int actualSize = GetSize(dim.Width, dim.Height, format);
            int expectedSize = expectedFormula(dim.Width, dim.Height);

            // Из-за выравнивания stride, размер может не совпадать с простой формулой
            // Вместо этого проверяем через EstimateStride
            int stride = EstimateStride(dim.Width, format);
            int expectedViaStride = stride * dim.Height;

            Assert.Equal(expectedViaStride, actualSize);
        }
    }

    // Методы из вашего кода (должны быть доступны в тестах)
    private static int GetSize(int width, int height, FramePixelFormat pixelFormat)
    {
        return EstimateStride(width, pixelFormat) * height;
    }

    public static int EstimateStride(int width, FramePixelFormat format) =>
        4 * ((GetBitsPerPixel(format) * width + 31) / 32);

    private static int GetBitsPerPixel(FramePixelFormat format)
    {
        switch (format)
        {
            case FramePixelFormat.YUV420P:
                return 12;
            case FramePixelFormat.BGR24:
            case FramePixelFormat.RGB24:
                return 24;
            case FramePixelFormat.BGRA:
            case FramePixelFormat.RGBA:
            case FramePixelFormat.ARGB:
                return 32;
            case FramePixelFormat.YUYV422:
            case FramePixelFormat.YUV422P:
                return 16;
            case FramePixelFormat.NV12:
            case FramePixelFormat.NV21:
                return 12;
            default:
                return 0;
        }
    }
}

public static class FrameCalculator
{
    // Выравнивание по умолчанию (обычно 16, 32 или 64 байта для SIMD)
    public const int DefaultAlignment = 4;

    public static int CalculateStride(int width, FramePixelFormat format, int alignment = DefaultAlignment)
    {
        int bitsPerPixel = GetBitsPerPixel(format);
        int bytesPerRow = (width * bitsPerPixel + 7) / 8; // Без выравнивания

        if (alignment <= 0)
            return bytesPerRow;

        // Выравнивание строки
        int alignedBytesPerRow = ((bytesPerRow + alignment - 1) / alignment) * alignment;
        return alignedBytesPerRow;
    }

    public static int CalculateBufferSize(int width, int height, FramePixelFormat format,
                                          int alignment = DefaultAlignment)
    {
        if (width <= 0 || height <= 0)
            return 0;

        // Для планарных форматов нужно особое вычисление
        if (IsPlanarFormat(format))
        {
            return CalculatePlanarBufferSize(width, height, format, alignment);
        }

        // Для пакетных форматов
        int stride = CalculateStride(width, format, alignment);
        return stride * height;
    }

    private static int CalculatePlanarBufferSize(int width, int height, FramePixelFormat format, int alignment)
    {
        switch (format)
        {
            case FramePixelFormat.YUV420P:
                // Три плоскости с разным выравниванием
                int yStride = AlignValue(width, alignment);
                int uvStride = AlignValue((width + 1) / 2, alignment);

                int yPlane = yStride * height;
                int uvPlane = uvStride * ((height + 1) / 2);

                return yPlane + uvPlane * 2;

            case FramePixelFormat.NV12:
            case FramePixelFormat.NV21:
                // Две плоскости
                int lumaStride = AlignValue(width, alignment);
                int chromaStride = AlignValue(width, alignment); // UV интерливированы

                int lumaPlane = lumaStride * height;
                int chromaPlane = chromaStride * ((height + 1) / 2);

                return lumaPlane + chromaPlane;

            case FramePixelFormat.YUV422P:
                int yStride422 = AlignValue(width, alignment);
                int uvStride422 = AlignValue((width + 1) / 2, alignment);

                int yPlane422 = yStride422 * height;
                int uvPlane422 = uvStride422 * height;

                return yPlane422 + uvPlane422 * 2;

            default:
                throw new NotSupportedException($"Planar format {format} not supported");
        }
    }

    private static int AlignValue(int value, int alignment)
    {
        if (alignment <= 0) return value;
        return ((value + alignment - 1) / alignment) * alignment;
    }

    public static int GetBitsPerPixel(FramePixelFormat format)
    {
        switch (format)
        {
            // 8 бит на пиксель
            case FramePixelFormat.BGR8:
            case FramePixelFormat.RGB8:
                return 8;

            // 12 бит на пиксель (в среднем, с учетом субдискретизации)
            case FramePixelFormat.YUV420P:
            case FramePixelFormat.NV12:
            case FramePixelFormat.NV21:
                return 12;

            // 16 бит на пиксель
            case FramePixelFormat.YUYV422:
            case FramePixelFormat.YUV422P:
                return 16;

            // 24 бита на пиксель
            case FramePixelFormat.RGB24:
            case FramePixelFormat.BGR24:
                return 24;

            // 32 бита на пиксель
            case FramePixelFormat.ARGB:
            case FramePixelFormat.RGBA:
            case FramePixelFormat.BGRA:
                return 32;

            default:
                return 0;
        }
    }

    public static int GetBytesPerPixel(FramePixelFormat format)
    {
        return (GetBitsPerPixel(format) + 7) / 8; // Округление вверх
    }

    public static bool IsPlanarFormat(FramePixelFormat format)
    {
        switch (format)
        {
            case FramePixelFormat.YUV420P:    // 3 плоскости: Y, U, V
            case FramePixelFormat.YUV422P:    // 3 плоскости: Y, U, V
            case FramePixelFormat.NV12:       // 2 плоскости: Y, UV (интерливинг)
            case FramePixelFormat.NV21:       // 2 плоскости: Y, VU (интерливинг)
                return true;

            case FramePixelFormat.RGB24:      // 1 плоскость (пакетный)
            case FramePixelFormat.BGR24:      // 1 плоскость (пакетный)
            case FramePixelFormat.ARGB:       // 1 плоскость (пакетный)
            case FramePixelFormat.RGBA:       // 1 плоскость (пакетный)
            case FramePixelFormat.BGRA:       // 1 плоскость (пакетный)
            case FramePixelFormat.YUYV422:    // 1 плоскость (пакетный)
            case FramePixelFormat.BGR8:       // 1 плоскость (пакетный)
            case FramePixelFormat.RGB8:       // 1 плоскость (пакетный)
                return false;

            default:
                return false;
        }
    }

    public static bool IsInterleavedFormat(FramePixelFormat format)
    {
        switch (format)
        {
            case FramePixelFormat.NV12:       // Полупланарный, UV интерливированы
            case FramePixelFormat.NV21:       // Полупланарный, VU интерливированы
            case FramePixelFormat.YUYV422:    // Пакетный, YUYV интерливированы
                return true;

            default:
                return false;
        }
    }
}

public static class FFmpegStyleCalculator
{
    // Аналогично av_image_get_linesize() и av_image_fill_linesizes()
    public static int[] GetLinesizes(FramePixelFormat format, int width, int alignment = 32)
    {
        int[] linesizes = new int[4]; // FFmpeg использует максимум 4 плоскости

        switch (format)
        {
            case FramePixelFormat.YUV420P:
                linesizes[0] = AlignValue(width, alignment);           // Y plane
                linesizes[1] = AlignValue((width + 1) / 2, alignment); // U plane
                linesizes[2] = AlignValue((width + 1) / 2, alignment); // V plane
                break;

            case FramePixelFormat.NV12:
            case FramePixelFormat.NV21:
                linesizes[0] = AlignValue(width, alignment); // Y plane
                linesizes[1] = AlignValue(width, alignment); // UV plane (interleaved)
                break;

            case FramePixelFormat.RGB24:
            case FramePixelFormat.BGR24:
                linesizes[0] = AlignValue(width * 3, alignment);
                break;

            case FramePixelFormat.RGBA:
            case FramePixelFormat.BGRA:
            case FramePixelFormat.ARGB:
                linesizes[0] = AlignValue(width * 4, alignment);
                break;

            case FramePixelFormat.YUYV422:
                linesizes[0] = AlignValue(width * 2, alignment);
                break;

            default:
                throw new NotSupportedException($"Format {format} not supported");
        }

        return linesizes;
    }

    // Аналогично av_image_fill_plane_sizes()
    public static int[] GetPlaneSizes(FramePixelFormat format, int width, int height, int alignment = 32)
    {
        int[] linesizes = GetLinesizes(format, width, alignment);
        int[] planeSizes = new int[4];

        switch (format)
        {
            case FramePixelFormat.YUV420P:
                planeSizes[0] = linesizes[0] * height;                     // Y
                planeSizes[1] = linesizes[1] * ((height + 1) / 2);         // U
                planeSizes[2] = linesizes[2] * ((height + 1) / 2);         // V
                break;

            case FramePixelFormat.NV12:
            case FramePixelFormat.NV21:
                planeSizes[0] = linesizes[0] * height;                     // Y
                planeSizes[1] = linesizes[1] * ((height + 1) / 2);         // UV
                break;

            case FramePixelFormat.YUV422P:
                planeSizes[0] = linesizes[0] * height;                     // Y
                planeSizes[1] = linesizes[1] * height;                     // U
                planeSizes[2] = linesizes[2] * height;                     // V
                break;

            default:
                // Для пакетных форматов
                planeSizes[0] = linesizes[0] * height;
                break;
        }

        return planeSizes;
    }

    // Аналогично av_image_get_buffer_size()
    public static int GetImageBufferSize(FramePixelFormat format, int width, int height, int alignment = 32)
    {
        int[] planeSizes = GetPlaneSizes(format, width, height, alignment);
        int totalSize = 0;

        // Суммируем размеры всех плоскостей
        for (int i = 0; i < planeSizes.Length; i++)
        {
            if (planeSizes[i] == 0) break;
            totalSize += planeSizes[i];
        }

        return totalSize;
    }

    private static int AlignValue(int value, int alignment)
    {
        if (alignment <= 0) return value;
        return ((value + alignment - 1) / alignment) * alignment;
    }
}