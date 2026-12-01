namespace OficinaDigital.Api.Seguranca;

/// <summary>
/// Cabeçalhos de segurança em todas as respostas da API. O nginx aplica a CSP
/// própria das páginas estáticas; a API só devolve JSON, então a política é a
/// mais restritiva possível.
/// </summary>
public sealed class CabecalhosSeguranca(RequestDelegate proximo)
{
    public Task InvokeAsync(HttpContext contexto)
    {
        contexto.Response.OnStarting(() =>
        {
            var h = contexto.Response.Headers;
            h["X-Content-Type-Options"] = "nosniff";
            h["X-Frame-Options"] = "DENY";
            h["Referrer-Policy"] = "no-referrer";
            h["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
            h["Cross-Origin-Opener-Policy"] = "same-origin";
            h["Cross-Origin-Resource-Policy"] = "same-origin";
            h["X-Permitted-Cross-Domain-Policies"] = "none";
            if (contexto.Request.Path.StartsWithSegments("/api"))
            {
                // Dados pessoais e financeiros não devem ficar em cache de navegador/proxy.
                h["Cache-Control"] = "no-store";
                h["Pragma"] = "no-cache";
            }
            h.Remove("Server");
            h.Remove("X-Powered-By");
            return Task.CompletedTask;
        });
        return proximo(contexto);
    }
}
