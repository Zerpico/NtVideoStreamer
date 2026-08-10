namespace NtStreamer.Codec.Encoder;

public static class FrameGenerator
{

    private static readonly byte[,] BarColors = new byte[8, 3]
    {
        {235,128,128},  //белый
        {210,16,146},   //желтый
        {170,166,16},   // бирюзовый
        {145,54,34},    //зеленый
        {106,202,222},  // фиолетовый
        {81,90,240},    //красный
        {41,240,110},   //синий
        {16,128,128}    // черный
    };

    public static void GenerateBoxYuvFrame(Span<byte> buffer, int index, int width, int height)
    {
        int yPlaneSize = width * height;
        int uvPlaneSize = width / 2 * (height / 2);

        // Y
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int pos = y * width + x;
                buffer[pos] = (byte)(x + y + index * 3);
            }
        }

        // Cb and Cr
        for (int y = 0; y < height / 2; y++)
        {
            for (int x = 0; x < width / 2; x++)
            {
                int uPos = yPlaneSize + y * (width / 2) + x;
                int vPos = uPos + uvPlaneSize;
                buffer[uPos] = (byte)(128 + y + index * 2);
                buffer[vPos] = (byte)(64 + x + index * 5);
            }
        }
    }

    public static void GenerateTvTestYuvFrame(Span<byte> buffer, int width, int height)
    {
        int stripeWidth = width / 8;
        int yPlaneSize = width * height;
        int uvPlaneSize = width / 2 * (height / 2);

        // Заполнение Y-плана
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int stripe = x / stripeWidth;
                if (stripe >= 8)
                    stripe = 7; // Обработка остатка
                int pos = y * width + x;
                buffer[pos] = BarColors[stripe, 0];
            }
        }

        // Заполнение U и V-планов (субсэмплировано 2x2)
        for (int y = 0; y < height / 2; y++)
        {
            for (int x = 0; x < width / 2; x++)
            {
                int stripe = x * 2 / stripeWidth;
                if (stripe >= 8)
                    stripe = 7;

                int uPos = yPlaneSize + y * (width / 2) + x;
                int vPos = uPos + uvPlaneSize;
                buffer[uPos] = BarColors[stripe, 1];
                buffer[vPos] = BarColors[stripe, 2];
            }
        }
    }

    // Шахматная доска (Checkerboard)
    public static void GenerateCheckerboardYuvFrame(Span<byte> buffer, int width, int height)
    {
        int yPlaneSize = width * height;
        int uvPlaneSize = width / 2 * (height / 2);
        int halfW = (width / 2) > 0 ? width / 2 : 1;
        int halfH = (height / 2) > 0 ? height / 2 : 1;

        int blockSize = 32; // Размер одного квадрата в пикселях

        // Y plane: Черные и белые квадраты
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                bool isWhite = ((x / blockSize) + (y / blockSize)) % 2 == 0;
                buffer[y * width + x] = (byte)(isWhite ? 235 : 16);
            }
        }

        // U and V planes: Нейтральный серый цвет (без оттенка)
        for (int y = 0; y < halfH; y++)
        {
            for (int x = 0; x < halfW; x++)
            {
                int uPos = yPlaneSize + y * halfW + x;
                int vPos = uPos + uvPlaneSize;
                buffer[uPos] = 128;
                buffer[vPos] = 128;
            }
        }
    }

    // Радужный градиент (Rainbow Gradient)
    public static void GenerateRainbowGradientYuvFrame(Span<byte> buffer, int width, int height)
    {
        int yPlaneSize = width * height;
        int uvPlaneSize = width / 2 * (height / 2);
        int halfW = (width / 2) > 0 ? width / 2 : 1;
        int halfH = (height / 2) > 0 ? height / 2 : 1;

        // Y plane: Вертикальный градиент яркости (сверху темно, снизу светло)
        for (int y = 0; y < height; y++)
        {
            byte yVal = (byte)(16 + (y * 219 / height));
            for (int x = 0; x < width; x++)
            {
                buffer[y * width + x] = yVal;
            }
        }

        // U and V planes: Цветовой спектр
        for (int y = 0; y < halfH; y++)
        {
            for (int x = 0; x < halfW; x++)
            {
                int uPos = yPlaneSize + y * halfW + x;
                int vPos = uPos + uvPlaneSize;

                // U: градиент слева направо (оттенки зеленого/красного)
                buffer[uPos] = (byte)(16 + (x * 224 / halfW));
                // V: градиент сверху вниз (оттенки синего/желтого)
                buffer[vPos] = (byte)(240 - (y * 224 / halfH));
            }
        }
    }


    // Движущийся мяч (Moving Ball)
    public static void GenerateMovingBallYuvFrame(Span<byte> buffer, int index, int width, int height)
    {
        int yPlaneSize = width * height;
        int uvPlaneSize = width / 2 * (height / 2);
        int halfW = (width / 2) > 0 ? width / 2 : 1;
        int halfH = (height / 2) > 0 ? height / 2 : 1;

        int radius = 40;
        int radiusSq = radius * radius;

        // Вычисляем координаты центра мяча с зацикливанием (modulo) от индекса
        int cx = (index * 13) % width;
        int cy = (index * 7) % height;

        // Y plane
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int dx = x - cx;
                int dy = y - cy;
                bool inBall = (dx * dx + dy * dy) < radiusSq;

                // Темный мяч на светлом фоне
                buffer[y * width + x] = (byte)(inBall ? 30 : 220);
            }
        }

        // U and V planes (с учетом субдискретизации 4:2:0)
        for (int y = 0; y < halfH; y++)
        {
            for (int x = 0; x < halfW; x++)
            {
                int uPos = yPlaneSize + y * halfW + x;
                int vPos = uPos + uvPlaneSize;

                int dx = (x * 2) - cx;
                int dy = (y * 2) - cy;
                bool inBall = (dx * dx + dy * dy) < radiusSq;

                buffer[uPos] = (byte)(inBall ? 200 : 128);
                buffer[vPos] = (byte)(inBall ? 90 : 128);
            }
        }
    }

    // Бегущие горизонтальные полосы (Scrolling Bars)
    public static void GenerateScrollingBarsYuvFrame(Span<byte> buffer, int index, int width, int height)
    {
        int yPlaneSize = width * height;
        int uvPlaneSize = width / 2 * (height / 2);
        int halfW = (width / 2) > 0 ? width / 2 : 1;
        int halfH = (height / 2) > 0 ? height / 2 : 1;

        int barHeight = 40;
        // Смещение полос вниз в зависимости от индекса кадра
        int scrollOffset = (index * 2) % (barHeight * 4);

        byte[,] colors = new byte[4, 3]
        {
            { 235, 128, 128 }, // Белый
            { 81, 90, 240 },   // Красный
            { 145, 54, 34 },   // Зеленый
            { 41, 240, 110 }   // Синий
        };

        // Y plane
        for (int y = 0; y < height; y++)
        {
            int barIndex = ((y + scrollOffset) / barHeight) % 4;
            byte yVal = colors[barIndex, 0];
            for (int x = 0; x < width; x++)
            {
                buffer[y * width + x] = yVal;
            }
        }

        // U and V planes
        for (int y = 0; y < halfH; y++)
        {
            // Умножаем y на 2, чтобы корректно привязаться к оригинальным координатам
            int barIndex = ((y * 2 + scrollOffset) / barHeight) % 4;
            byte uVal = colors[barIndex, 1];
            byte vVal = colors[barIndex, 2];

            for (int x = 0; x < halfW; x++)
            {
                int uPos = yPlaneSize + y * halfW + x;
                int vPos = uPos + uvPlaneSize;
                buffer[uPos] = uVal;
                buffer[vPos] = vVal;
            }
        }
    }
}
