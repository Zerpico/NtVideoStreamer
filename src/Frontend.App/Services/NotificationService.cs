using Microsoft.AspNetCore.Components;
using MudBlazor;
using NtStreamer.Frontend.Models;

namespace NtStreamer.Frontend.Services;

public interface INotificationService
{
    void ShowSuccess(string message, string? title = null);
    void ShowError(string message, string? title = null);
    void ShowWarning(string message, string? title = null);
    void ShowInfo(string message, string? title = null);
    void ShowException(Exception ex, string? title = null);
}

public class NotificationService : INotificationService
{
    private readonly ISnackbar _snackbar;

    public NotificationService(ISnackbar snackbar)
    {
        _snackbar = snackbar;
    }

    public void ShowSuccess(string message, string? title = null)
    {
        var fullMessage = FormatMessage(message, title);
        _snackbar.Add(fullMessage, Severity.Success, config =>
        {
            config.Icon = Icons.Material.Filled.CheckCircle;
            config.ShowCloseIcon = true;
        });
    }

    public void ShowError(string message, string? title = null)
    {
        var fullMessage = FormatMessage(message, title);
        _snackbar.Add(fullMessage, Severity.Error, config =>
        {
            config.Icon = Icons.Material.Filled.Error;
            config.ShowCloseIcon = true;
            config.VisibleStateDuration = 10000; // Дольше показываем ошибки
        });
    }

    public void ShowWarning(string message, string? title = null)
    {
        var fullMessage = FormatMessage(message, title);
        _snackbar.Add(fullMessage, Severity.Warning, config =>
        {
            config.Icon = Icons.Material.Filled.Warning;
            config.ShowCloseIcon = true;
        });
    }

    public void ShowInfo(string message, string? title = null)
    {
        var fullMessage = FormatMessage(message, title);
        _snackbar.Add(fullMessage, Severity.Info, config =>
        {
            config.Icon = Icons.Material.Filled.Info;
            config.ShowCloseIcon = true;
        });
    }

    public void ShowException(Exception ex, string? title = null)
    {
        var message = GetExceptionMessage(ex);
        var fullMessage = FormatMessage(message, title ?? "Ошибка");

        _snackbar.Add(fullMessage, Severity.Error, config =>
        {
            config.Icon = Icons.Material.Filled.ErrorOutline;
            config.ShowCloseIcon = true;
            config.VisibleStateDuration = 5000; // Ошибки показываем дольше
            config.Action = "Подробнее";
            config.OnClick = snackbar =>
            {
                ShowExceptionDetails(ex);
                return Task.CompletedTask;
            };
        });
    }

    private MarkupString FormatMessage(string message, string? title)
    {
        return string.IsNullOrEmpty(title)
            ? new MarkupString(message)
            : new MarkupString($"<strong>{title}</strong><br/>{message}");
    }

    private string GetExceptionMessage(Exception ex)
    {
        // HTTP ошибки
        if (ex is HttpRequestException httpEx)
        {
            return httpEx.StatusCode switch
            {
                System.Net.HttpStatusCode.NotFound => "Ресурс не найден (404)",
                System.Net.HttpStatusCode.Unauthorized => "Требуется авторизация (401)",
                System.Net.HttpStatusCode.Forbidden => "Доступ запрещен (403)",
                System.Net.HttpStatusCode.RequestTimeout => "Таймаут запроса (408)",
                System.Net.HttpStatusCode.BadRequest => "Неверный запрос (400)",
                System.Net.HttpStatusCode.InternalServerError => "Внутренняя ошибка сервера (500)",
                System.Net.HttpStatusCode.ServiceUnavailable => "Сервис временно недоступен (503)",
                System.Net.HttpStatusCode.GatewayTimeout => "Таймаут шлюза (504)",
                null => "Ошибка подключения к серверу",
                _ => $"Ошибка HTTP {(int)httpEx.StatusCode}: {ex.Message}"
            };
        }

        // Таймауты
        if (ex is TaskCanceledException)
            return "Таймаут запроса. Сервер не ответил вовремя.";

        // API исключения (если используете NSwag)
        if (ex.GetType().Name == "ApiException")
        {
            var statusCode = ex.GetType().GetProperty("StatusCode")?.GetValue(ex);
            if (statusCode != null)
                return $"Ошибка API: {(int)statusCode}";
        }

        return ex.Message;
    }

    private void ShowExceptionDetails(Exception ex)
    {
        var details = GetExceptionDetails(ex);
        _snackbar.Add(new MarkupString($"<strong>Детали ошибки:</strong><br/>{details}"),
                     Severity.Error,
                     config =>
                     {
                         config.Icon = Icons.Material.Filled.BugReport;
                         config.RequireInteraction = true;
                         config.VisibleStateDuration = 10000;
                     });
    }

    private string GetExceptionDetails(Exception ex)
    {
        var details = new List<string>
        {
            $"Тип: {ex.GetType().Name}",
            $"Сообщение: {ex.Message}"
        };

        if (ex.StackTrace != null)
        {
            // Берем только первые 2 строки стектрейса
            var stackLines = ex.StackTrace.Split('\n')
                .Take(2)
                .Select(line => line.Trim())
                .Where(line => !string.IsNullOrEmpty(line));

            if (stackLines.Any())
            {
                details.Add($"Стек: {string.Join(" → ", stackLines)}");
            }
        }

        if (ex.InnerException != null)
        {
            details.Add($"Внутренняя ошибка: {ex.InnerException.Message}");
        }

        return string.Join("<br/>", details);
    }
}