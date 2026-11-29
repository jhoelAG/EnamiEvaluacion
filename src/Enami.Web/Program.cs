using System.Security.Claims;
using Enami.Datos;
using Enami.Dominio.Servicios;
using Enami.Web.Components;
using Enami.Web.Servicios;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
// Las consultas a las API de mercado solo dejan en el registro los avisos, no el detalle de cada solicitud HTTP.
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);

// Persistencia (SQL Server o memoria, según "Persistencia" en appsettings.json) y servicios de dominio.
builder.Services.AddPersistenciaEnami(builder.Configuration);
// Membrete del dictamen en PDF (sección «Dictamen»: logo oficial, color corporativo y leyenda al pie).
builder.Services.AddDictamenEnami(builder.Configuration, builder.Environment.ContentRootPath);
// RF-22: cada 30 minutos en horario hábil revisa las aprobaciones con el plazo vencido (recordatorio y escalamiento por BOT-03)
builder.Services.AddHostedService<RevisionPlazosAprobacion>();

// Inicio de sesión con cookie (RF-11): expira tras 30 minutos sin actividad y se revalida contra la base cada minuto,
// de modo que un usuario deshabilitado pierde el acceso aunque tenga la página abierta (HU-01).
int minutosSesion = builder.Configuration.GetValue("Seguridad:MinutosInactividad", 30);
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/cuenta/ingresar";
        o.LogoutPath = "/cuenta/salir";
        o.AccessDeniedPath = "/cuenta/sin-permiso";
        o.ExpireTimeSpan = TimeSpan.FromMinutes(minutosSesion);
        o.SlidingExpiration = true;
        o.Cookie.Name = "enami.sesion";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        // fuera de desarrollo la cookie de sesión solo viaja por HTTPS
        o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    });
// Claves con que se cifran las cookies de sesión: en Azure App Service se guardan en /home (almacenamiento persistente),
// para que una nueva publicación o un reinicio no cierre las sesiones abiertas de los usuarios.
if (Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME") is not null)
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(Environment.GetEnvironmentVariable("HOME") ?? "/home", "claves-sesion")))
        .SetApplicationName("EnamiEvaluacion.Web");
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<AuthenticationStateProvider, RevalidacionSesion>();
builder.Services.AddScoped<AvisoPendiente>();

// Dólar y precio del cobre por API (con edición manual en «Dólar y minerales»); se consulta al iniciar y cada hora.
builder.Services.Configure<OpcionesMercado>(builder.Configuration.GetSection("Mercado"));
builder.Services.AddHttpClient<ConsultaMercado>();
builder.Services.AddHostedService<ConsultaMercadoAutomatica>();

// Límite de intentos de ingreso por dirección IP (además del bloqueo por cuenta tras 5 intentos fallidos, en ServicioUsuarios):
// frena que se prueben contraseñas en muchas cuentas desde un mismo equipo.
builder.Services.AddRateLimiter(o =>
{
    o.AddPolicy("ingreso", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.OnRejected = (contexto, _) =>
    {
        contexto.HttpContext.Response.Redirect("/cuenta/ingresar?error=3");
        return ValueTask.CompletedTask;
    };
});

// La cookie del token antifalsificación de los formularios, igual que la de sesión, solo viaja por HTTPS fuera de desarrollo (OWASP ZAP 10011).
builder.Services.AddAntiforgery(o =>
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddHubOptions(o => o.MaximumReceiveMessageSize = 64 * 1024);

var app = builder.Build();

// Fuera de desarrollo, con el flujo de aprobación configurado, la clave para firmar los correos de aprobación es obligatoria.
if (!app.Environment.IsDevelopment() && (app.Configuration.GetSection("Flujos").Get<OpcionesFlujos>()?.FaltaClaveFirma ?? false))
    throw new InvalidOperationException("Falta Flujos:ClaveFirma: sin ella los correos de aprobación no llevan el código firmado y la API los rechazaría.");

// Crea la base de datos y los catálogos; si la base está vacía y existe la carpeta de planillas, las carga.
app.Services.PrepararBaseDatos(app.Environment.ContentRootPath, cargarPlanillas: true);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
// Encabezados de seguridad (RNF-03, OWASP): impiden mostrar la aplicación dentro de otro sitio (clickjacking), que el navegador
// adivine tipos de archivo y que se filtre la dirección en los enlaces externos, y desactivan permisos que la aplicación no usa.
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
    // Política de contenido: todo se carga desde el propio sitio; la conexión en vivo de Blazor usa wss al mismo servidor.
    // 'unsafe-inline' queda en scripts y estilos porque Blazor escribe el mapa de módulos y estilos en línea (riesgo aceptado, ZAP 10055).
    h["Content-Security-Policy"] = "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; " +
        $"img-src 'self' data:; font-src 'self'; connect-src 'self' wss://{ctx.Request.Host}; " +
        "frame-ancestors 'none'; object-src 'none'; base-uri 'self'; form-action 'self'";
    await next();
});

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// Ingreso y salida (formularios de la página de inicio de sesión y del menú)
app.MapPost("/cuenta/validar", async (HttpContext http, IAntiforgery antiforgery, ServicioUsuarios usuarios) =>
{
    // El token antifalsificación se valida aquí (y no de forma automática) para que un formulario vencido o una petición sin token
    // reciban un aviso en la pantalla de ingreso y no un error 500 (OWASP ZAP 90022).
    if (!http.Request.HasFormContentType || !await antiforgery.IsRequestValidAsync(http))
        return Results.Redirect("/cuenta/ingresar?error=4");
    var form = await http.Request.ReadFormAsync();
    string correo = form["correo"].ToString(), clave = form["clave"].ToString();
    string? returnUrl = form["returnUrl"].ToString();
    var sesion = string.IsNullOrWhiteSpace(correo) || string.IsNullOrEmpty(clave) ? null : usuarios.Autenticar(correo, clave);
    if (sesion is null)
    {
        // con el ingreso bloqueado se informa cuánto falta; si no, el mensaje no dice si el correo existe.
        // El correo no se devuelve en la dirección: quedaría en el historial del navegador y en los registros (OWASP ZAP 10024).
        var bloqueo = string.IsNullOrWhiteSpace(correo) ? null : usuarios.Bloqueo(correo);
        var error = bloqueo is TimeSpan b ? $"2&minutos={Math.Max(1, (int)Math.Ceiling(b.TotalMinutes))}" : "1";
        return Results.Redirect($"/cuenta/ingresar?error={error}&returnUrl={Uri.EscapeDataString(string.IsNullOrEmpty(returnUrl) ? "/" : returnUrl)}");
    }
    await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, Sesion.Principal(sesion));
    return Results.LocalRedirect(string.IsNullOrEmpty(returnUrl) || !returnUrl.StartsWith('/') || returnUrl.StartsWith("//") ? "/" : returnUrl);
}).AllowAnonymous().RequireRateLimiting("ingreso").DisableAntiforgery(); // el token se valida arriba, a mano

app.MapMethods("/cuenta/salir", ["GET", "POST"], async (HttpContext http, string? motivo) =>
{
    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect(motivo == "inactividad" ? "/cuenta/ingresar?expirada=1" : "/cuenta/ingresar");
}).AllowAnonymous().DisableAntiforgery();

// Exportación del historial de evaluaciones a Excel (RF-29): lo mismo que el usuario ve en la bandeja
app.MapGet("/exportar/evaluaciones", (HttpContext http, ServicioExportacion exportacion, string? estado, string? texto) =>
{
    var usuario = http.User.Usuario();
    if (usuario is null) return Results.Unauthorized();
    var archivo = exportacion.Evaluaciones(usuario, string.IsNullOrWhiteSpace(estado) ? null : estado, texto);
    return Results.File(archivo, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"evaluaciones-{DateTime.Now:yyyy-MM-dd-HHmm}.xlsx");
}).RequireAuthorization();

// Tablero de gestión a Excel, con los filtros de la pantalla (solo los roles que ven el tablero; queda en la auditoría)
app.MapGet("/exportar/tablero", (HttpContext http, ServicioExportacionTablero exportacion,
    string? desde, string? hasta, string? oficina, string? instrumento, string? ingeniero) =>
{
    var usuario = http.User.Usuario();
    if (usuario is null) return Results.Unauthorized();
    // los filtros vacíos («todas las oficinas») llegan como texto vacío: se leen a mano para no rechazar la descarga
    var tHoy = DateTime.Today;
    var tDesde = DateTime.TryParseExact(desde, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var tFd) ? tFd : new DateTime(tHoy.Year, 1, 1);
    var tHasta = DateTime.TryParseExact(hasta, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var tFh) ? tFh : tHoy;
    if (tHasta < tDesde) (tDesde, tHasta) = (tHasta, tDesde);
    int? idOficina = int.TryParse(oficina, out var tOf) ? tOf : null;
    byte? idInstrumento = byte.TryParse(instrumento, out var tIn) ? tIn : null;
    int? idIngeniero = int.TryParse(ingeniero, out var tIng) ? tIng : null;
    var archivo = exportacion.Exportar(usuario, new FiltroTablero(tDesde, tHasta, idOficina, idInstrumento, idIngeniero));
    return Results.File(archivo, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"tablero-gestion-{DateTime.Now:yyyy-MM-dd-HHmm}.xlsx");
}).RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute { Roles = $"{Enami.Dominio.Modelo.Roles.Jefatura},{Enami.Dominio.Modelo.Roles.Subgerente},{Enami.Dominio.Modelo.Roles.Administrador}" });

// Dictamen de una evaluación en PDF (mismo alcance por rol que la bandeja; la descarga queda en la auditoría)
app.MapGet("/exportar/dictamen/{id:long}", (long id, HttpContext http, ServicioDictamen dictamen) =>
{
    var usuario = http.User.Usuario();
    if (usuario is null) return Results.Unauthorized();
    try
    {
        return dictamen.Generar(id, usuario) is { } d ? Results.File(d.Contenido, "application/pdf", d.Archivo) : Results.NotFound();
    }
    catch (ErrorNegocio ex)
    {
        return Results.BadRequest(ex.Message);
    }
}).RequireAuthorization();

// Punto de salud para el monitoreo (sección 6.1 del informe): responde sin consultar la base de datos.
app.MapGet("/health/live", () => Results.Ok(new { estado = "ok", servicio = "Enami.Web", hora = DateTime.Now })).AllowAnonymous();

app.Run();

public partial class Program;
