using DinkToPdf.Contracts;
using DinkToPdf;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SRAUMOAR.Modelos;
using SRAUMOAR.Servicios;
using SRAUMOAR.Entidades.Generales;
using System.Globalization;
using NuGet.Packaging;
using OfficeOpenXml;
using Microsoft.AspNetCore.DataProtection;
using SRAUMOAR.Servicios.FacturacionElectronica;

var builder = WebApplication.CreateBuilder(args);

// Configurar licencia de QuestPDF
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;


var culture = new CultureInfo("es-SV"); // El Salvador
culture.NumberFormat.CurrencySymbol = "$";
culture.NumberFormat.CurrencyDecimalSeparator = ".";
culture.NumberFormat.CurrencyGroupSeparator = ",";
culture.NumberFormat.CurrencyDecimalDigits = 2;

CultureInfo.DefaultThreadCurrentCulture = culture;
CultureInfo.DefaultThreadCurrentUICulture = culture;

// Registrar el servicio de alumnos
builder.Services.AddScoped<IAlumnoService, AlumnoService>();
builder.Services.AddScoped<DocumentosAlumnoService>();

// Registrar el servicio de email
builder.Services.AddScoped<IEmailService, EmailService>();

// Registrar el servicio de respaldos
builder.Services.AddScoped<IBackupService, BackupService>();
builder.Services.AddScoped<PermisosVistaService>();

// Registrar el servicio de configuración del emisor
builder.Services.AddScoped<EmisorConfigService>();



// Add services to the container.
builder.Services.AddDbContext<Contexto>(
        options => options.UseSqlServer(
            builder.Configuration.GetConnectionString("Conexion")
        )
    );
builder.Services.AddScoped<ICorrelativoService, CorrelativoService>();

builder.Services.AddSingleton(typeof(IConverter), new SynchronizedConverter(new PdfTools()));
// Agregar despu�s de AddRazorPages()
builder.Services.AddScoped<PdfService>();
builder.Services.AddScoped<ReporteInscripcionesService>();
builder.Services.AddScoped<ReporteInscripcionesExcelService>();
builder.Services.AddScoped<ReporteCuadroEstadisticoService>();
builder.Services.AddScoped<ReporteInsolventesService>();
builder.Services.AddScoped<ReporteAlumnosService>();
builder.Services.AddScoped<ReporteDesercionesService>();
// En Program.cs
builder.Services.Configure<EmisorConfig>(
    builder.Configuration.GetSection("EMISOR"));
builder.Services.AddRazorPages();
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.Name = "XSRF-TOKEN";
    options.Cookie.HttpOnly = false;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.MaxAge = TimeSpan.FromHours(2); // Token válido por 2 horas
    options.HeaderName = "X-XSRF-TOKEN";
    options.SuppressXFrameOptionsHeader = false;
    
    // Configuración más permisiva para desarrollo
    if (builder.Environment.IsDevelopment())
    {
        options.Cookie.MaxAge = TimeSpan.FromHours(4); // Tokens más largos en desarrollo
    }
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddCookie(options =>
        {
            options.LoginPath = "/Index";
            options.AccessDeniedPath = "/AccessDenied";
            options.LogoutPath = "/salir";
        });
builder.Services.AddHttpClient();
// No reenviar credenciales ni JSON fiscales a destinos indicados por una redirección.
builder.Services.AddHttpClient("HaciendaDte").ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddMemoryCache();
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.Cookie.Name = "SRAUMOAR.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.IdleTimeout = TimeSpan.FromHours(8);
});
builder.Services.AddScoped<AnunciosService>();
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "storage", "keys")))
    .SetApplicationName("SRAUMOAR");

builder.Services.AddScoped<IConfiguracionFeService, ConfiguracionFeService>();
builder.Services.AddScoped<ICertificadoStorageService, CertificadoStorageService>();
builder.Services.AddScoped<ICatalogoFeService, CatalogoFeService>();
builder.Services.AddScoped<CatalogoFeSeeder>();
builder.Services.AddScoped<IDteJsonFactory, DteJsonFactory>();
builder.Services.AddScoped<IFirmadorDteService, FirmadorDteService>();
builder.Services.AddScoped<ITokenHaciendaService, TokenHaciendaService>();
builder.Services.AddScoped<IHaciendaDteClient, HaciendaDteClient>();
builder.Services.AddScoped<IDteTransmisionService, DteTransmisionService>();
builder.Services.AddScoped<IDteConsultaClient, DteConsultaClient>();
builder.Services.AddScoped<IDteConciliacionService, DteConciliacionService>();
builder.Services.AddScoped<IDteEmisionRecuperacionService, DteEmisionRecuperacionService>();
builder.Services.AddScoped<IDteNotaService, DteNotaService>();
builder.Services.AddScoped<IDteRetornoService, DteRetornoService>();
builder.Services.AddScoped<IDtePdfService, DtePdfService>();
builder.Services.AddScoped<ISmtpConfigurationService, SmtpConfigurationService>();
builder.Services.AddScoped<IDteEmailSender, DteEmailSender>();
builder.Services.AddScoped<IDteEmailQueueService, DteEmailQueueService>();
builder.Services.AddHostedService<DteEmailQueueWorker>();
builder.Services.AddAuthorization(options =>
    {
        options.FallbackPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build();

        options.AddPolicy("RequireAdministratorRole", policy => policy.RequireRole("Administrador"));
        options.AddPolicy("RequireAdministracionRole", policy => policy.RequireRole("Administracion"));
        options.AddPolicy("RequireContabilidadRole", policy => policy.RequireRole("Contabilidad"));
        options.AddPolicy("RequireDocentesRole", policy => policy.RequireRole("Docentes"));
        options.AddPolicy("RequireEstudiantesRole", policy => policy.RequireRole("Estudiantes"));
    });

    // ...

var app = builder.Build();

// El territorio fiscal se comparte con alumnos y facturación; mantener la tabla
// disponible evita que una base nueva dependa de una importación manual.
using (var scope = app.Services.CreateScope())
{
    var seeder = scope.ServiceProvider.GetRequiredService<CatalogoFeSeeder>();
    await seeder.SembrarTerritorioAsync();
}

//qu� otras configuraciones hacen falta



// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}



app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseSession();
app.UseAuthentication();
app.UseAuthorization();

app.MapRazorPages();
app.MapControllers(); // Añade esta línea si usas controladores


app.Run();
