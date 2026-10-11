namespace NtStreamer.SDK.Models;

public static class StoragePageLimits
{
    /// <summary>Страница по умолчанию, если размер не указан.</summary>
    public const int Default = 50;

    /// <summary>Наименьший допустимый размер страницы.</summary>
    public const int Min = 1;

    /// <summary>
    /// Наибольший допустимый размер страницы: больше - и без того тянет разбор метаданных каждого
    /// файла, а список живёт в шаге мастера, где окно видно целиком.
    /// </summary>
    public const int Max = 200;
}
