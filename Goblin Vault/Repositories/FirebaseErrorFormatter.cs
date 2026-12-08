using System.Net;
using System.Net.Http;

namespace Goblin_Vault.Repositories;

public static class FirebaseErrorFormatter
{
    public static string FromResponse(string operation, HttpResponseMessage response)
    {
        var statusCode = (int)response.StatusCode;
        var reason = response.ReasonPhrase ?? response.StatusCode.ToString();

        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                $"{operation}: permission denied ({statusCode}). Sign in again and check Realtime Database rules.",
            HttpStatusCode.NotFound =>
                $"{operation}: database endpoint not found ({statusCode}). Check the Realtime Database URL.",
            HttpStatusCode.BadRequest =>
                $"{operation}: request rejected ({statusCode}). Check Firebase URL, auth token, and data shape.",
            HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout =>
                $"{operation}: network timeout ({statusCode}). Check connection and retry.",
            _ => $"{operation}: {statusCode} {reason}"
        };
    }

    public static string FromException(string operation, Exception exception)
    {
        return exception switch
        {
            TaskCanceledException => $"{operation}: network timeout. Check connection and retry.",
            HttpRequestException => $"{operation}: network unavailable. Check connection and retry. {exception.Message}",
            _ => $"{operation}: {exception.Message}"
        };
    }
}
