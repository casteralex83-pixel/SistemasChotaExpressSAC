using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SistemaChotaExpress.Data;
using SistemaChotaExpress.Models;
using SistemaChotaExpress.Services;

AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.All;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddAntiforgery(options =>
{
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.Cookie.HttpOnly = true;
});

builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add(new ResponseCacheAttribute
    {
        NoStore = true,
        Location = ResponseCacheLocation.None
    });
});

string? discoveredPostgres = null;
try
{
    foreach (System.Collections.DictionaryEntry env in Environment.GetEnvironmentVariables())
    {
        string val = env.Value?.ToString()?.Trim() ?? "";
        if (val.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) ||
            val.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            discoveredPostgres = val;
            break;
        }
    }

    if (string.IsNullOrWhiteSpace(discoveredPostgres))
    {
        var pgHost = Environment.GetEnvironmentVariable("PGHOST") ?? Environment.GetEnvironmentVariable("POSTGRES_HOST");
        var pgUser = Environment.GetEnvironmentVariable("PGUSER") ?? Environment.GetEnvironmentVariable("POSTGRES_USER");
        var pgPass = Environment.GetEnvironmentVariable("PGPASSWORD") ?? Environment.GetEnvironmentVariable("POSTGRES_PASSWORD");
        var pgDb = Environment.GetEnvironmentVariable("PGDATABASE") ?? Environment.GetEnvironmentVariable("POSTGRES_DB");
        var pgPort = Environment.GetEnvironmentVariable("PGPORT") ?? Environment.GetEnvironmentVariable("POSTGRES_PORT") ?? "5432";

        if (!string.IsNullOrWhiteSpace(pgHost) && !string.IsNullOrWhiteSpace(pgUser))
        {
            discoveredPostgres = $"Host={pgHost};Port={pgPort};Username={pgUser};Password={pgPass};Database={pgDb};SslMode=Prefer;TrustServerCertificate=true;";
        }
    }
}
catch { }

string? configuredConn = builder.Configuration.GetConnectionString("CadenaChotaExpress");
if (!System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
{
    if (configuredConn != null && configuredConn.Contains("localdb", StringComparison.OrdinalIgnoreCase))
    {
        configuredConn = null;
    }
}

string rawConn =
    discoveredPostgres
    ?? Environment.GetEnvironmentVariable("DATABASE_URL")
    ?? Environment.GetEnvironmentVariable("DATABASE_PUBLIC_URL")
    ?? Environment.GetEnvironmentVariable("POSTGRES_URL")
    ?? Environment.GetEnvironmentVariable("POSTGRESQL_URL")
    ?? Environment.GetEnvironmentVariable("URL_DE_LA_BASE_DE_DATOS")
    ?? Environment.GetEnvironmentVariable("URL DE LA BASE DE DATOS")
    ?? Environment.GetEnvironmentVariable("SQLSERVER_CONNECTION_STRING")
    ?? configuredConn
    ?? (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows)
        ? "Server=(localdb)\\mssqllocaldb;Database=SistemaChotaExpress_BD;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True"
        : "");

bool isPostgres = !string.IsNullOrWhiteSpace(rawConn) &&
                  (rawConn.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) ||
                   rawConn.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase) ||
                   rawConn.Contains("Host=", StringComparison.OrdinalIgnoreCase));

string finalConn = rawConn;
if (isPostgres && (rawConn.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) || rawConn.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)))
{
    try
    {
        var uri = new Uri(rawConn);
        var userInfo = uri.UserInfo.Split(':');
        var csb = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : "",
            Database = uri.AbsolutePath.TrimStart('/'),
            SslMode = SslMode.Prefer,
            TrustServerCertificate = true
        };
        finalConn = csb.ConnectionString;
    }
    catch {  }
}

builder.Services.AddDbContext<AppDbContext>(options =>
{
    if (isPostgres)
    {
        options.UseNpgsql(finalConn);
    }
    else
    {
        options.UseSqlServer(finalConn, sqlOptions =>
        {
            sqlOptions.EnableRetryOnFailure(
                maxRetryCount: 5,
                maxRetryDelay: TimeSpan.FromSeconds(10),
                errorNumbersToAdd: null);
        });
    }
});

builder.Services.AddHttpClient();
builder.Services.AddScoped<IDocumentLookupService, DocumentLookupService>();
builder.Services.AddScoped<SunatService>();

builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromHours(2);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Login/Login";
        options.AccessDeniedPath = "/Login/AccesoDenegado";
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.Cookie.HttpOnly = true;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
    });

var port = Environment.GetEnvironmentVariable("PORT") ?? "8080";
builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

var app = builder.Build();

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
}

app.UseStaticFiles();
app.UseRouting();

app.UseSession();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Login}/{action=Login}/{id?}");

using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    try
    {
        var context = services.GetRequiredService<AppDbContext>();

        context.Database.EnsureCreated();

        try
        {
            if (isPostgres)
            {
                context.Database.ExecuteSqlRaw(@"
                    CREATE TABLE IF NOT EXISTS ""Encomiendas"" (
                        ""Id_Encomienda"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                        ""CodigoSeguimiento"" character varying(20) NOT NULL,
                        ""NombreRemitente"" character varying(100) NOT NULL,
                        ""DniRemitente"" character varying(15),
                        ""TelefonoRemitente"" character varying(15),
                        ""NombreDestinatario"" character varying(100) NOT NULL,
                        ""DniDestinatario"" character varying(15),
                        ""TelefonoDestinatario"" character varying(15),
                        ""Descripcion"" character varying(200) NOT NULL,
                        ""PesoKg"" numeric(8,2),
                        ""PrecioEnvio"" numeric(10,2) NOT NULL,
                        ""Id_Ruta"" integer,
                        ""Estado"" character varying(20) NOT NULL DEFAULT 'Registrado',
                        ""Observaciones"" character varying(300),
                        ""FechaRegistro"" timestamp without time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
                        ""FechaEntrega"" timestamp without time zone,
                        ""TurnoSalida"" character varying(50),
                        ""NombreConductor"" character varying(100),
                        ""Id_Usuario"" integer
                    );
                    CREATE INDEX IF NOT EXISTS ""IX_Encomiendas_Id_Ruta"" ON ""Encomiendas"" (""Id_Ruta"");
                    CREATE INDEX IF NOT EXISTS ""IX_Encomiendas_Id_Usuario"" ON ""Encomiendas"" (""Id_Usuario"");
                    ALTER TABLE ""Encomiendas"" ADD COLUMN IF NOT EXISTS ""TurnoSalida"" character varying(50);
                    ALTER TABLE ""Encomiendas"" ADD COLUMN IF NOT EXISTS ""NombreConductor"" character varying(100);
                    ALTER TABLE ""Encomiendas"" ADD COLUMN IF NOT EXISTS ""RucRemitente"" character varying(15);
                    ALTER TABLE ""Encomiendas"" ADD COLUMN IF NOT EXISTS ""RucDestinatario"" character varying(15);
                    ALTER TABLE ""Encomiendas"" ADD COLUMN IF NOT EXISTS ""ClaveEnvio"" character varying(20);
                    ALTER TABLE ""Encomiendas"" ADD COLUMN IF NOT EXISTS ""MetodoPago"" character varying(30) DEFAULT 'Efectivo';
                    ALTER TABLE ""Encomiendas"" ADD COLUMN IF NOT EXISTS ""CantidadPaquetes"" integer NOT NULL DEFAULT 1;
                    ALTER TABLE ""Encomiendas"" ADD COLUMN IF NOT EXISTS ""OficinaActual"" character varying(80);
                    ALTER TABLE ""Encomiendas"" ADD COLUMN IF NOT EXISTS ""FechaLlegadaOficina"" timestamp without time zone;
                    ALTER TABLE ""Encomiendas"" ADD COLUMN IF NOT EXISTS ""DniEntregaValidado"" character varying(20);
                    ALTER TABLE ""Encomiendas"" ADD COLUMN IF NOT EXISTS ""UsuarioEntrega"" character varying(100);
                    ALTER TABLE ""Encomiendas"" ADD COLUMN IF NOT EXISTS ""CodigoConstanciaEntrega"" character varying(30);
                    ALTER TABLE ""Encomiendas"" ADD COLUMN IF NOT EXISTS ""EvidenciaEntregaFoto"" text;
                    ALTER TABLE ""Buses"" ADD COLUMN IF NOT EXISTS ""NumeroLicencia"" character varying(20);
                    ALTER TABLE ""Buses"" ADD COLUMN IF NOT EXISTS ""Marca"" character varying(50) DEFAULT 'Toyota';
                    ALTER TABLE ""Usuarios"" ADD COLUMN IF NOT EXISTS ""AgenciaAsignada"" character varying(50);

                    CREATE TABLE IF NOT EXISTS ""ProformasViajes"" (
                        ""Id_Proforma"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                        ""CodigoProforma"" character varying(25) NOT NULL,
                        ""NombreCliente"" character varying(120) NOT NULL,
                        ""TipoDocumento"" character varying(10) NOT NULL DEFAULT 'DNI',
                        ""NumeroDocumento"" character varying(20),
                        ""TelefonoCliente"" character varying(20),
                        ""Id_Ruta"" integer,
                        ""FechaViaje"" timestamp without time zone NOT NULL,
                        ""HoraSalida"" character varying(50),
                        ""TipoServicio"" character varying(60) NOT NULL,
                        ""CantidadPasajeros"" integer NOT NULL DEFAULT 15,
                        ""PrecioUnitario"" numeric(10,2),
                        ""PrecioTotal"" numeric(10,2) NOT NULL,
                        ""ValidezDias"" integer NOT NULL DEFAULT 5,
                        ""Observaciones"" character varying(500),
                        ""Estado"" character varying(20) NOT NULL DEFAULT 'Emitida',
                        ""FechaEmision"" timestamp without time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
                        ""Id_Usuario"" integer
                    );
                    CREATE INDEX IF NOT EXISTS ""IX_ProformasViajes_Id_Ruta"" ON ""ProformasViajes"" (""Id_Ruta"");
                    CREATE INDEX IF NOT EXISTS ""IX_ProformasViajes_Id_Usuario"" ON ""ProformasViajes"" (""Id_Usuario"");
                ");
            }
            else
            {
                context.Database.ExecuteSqlRaw(@"
                    IF COL_LENGTH('Encomiendas', 'TurnoSalida') IS NULL ALTER TABLE Encomiendas ADD TurnoSalida nvarchar(50) NULL;
                    IF COL_LENGTH('Encomiendas', 'NombreConductor') IS NULL ALTER TABLE Encomiendas ADD NombreConductor nvarchar(100) NULL;
                    IF COL_LENGTH('Encomiendas', 'RucRemitente') IS NULL ALTER TABLE Encomiendas ADD RucRemitente nvarchar(15) NULL;
                    IF COL_LENGTH('Encomiendas', 'RucDestinatario') IS NULL ALTER TABLE Encomiendas ADD RucDestinatario nvarchar(15) NULL;
                    IF COL_LENGTH('Encomiendas', 'ClaveEnvio') IS NULL ALTER TABLE Encomiendas ADD ClaveEnvio nvarchar(20) NULL;
                    IF COL_LENGTH('Encomiendas', 'MetodoPago') IS NULL ALTER TABLE Encomiendas ADD MetodoPago nvarchar(30) NULL DEFAULT 'Efectivo';
                    IF COL_LENGTH('Encomiendas', 'CantidadPaquetes') IS NULL ALTER TABLE Encomiendas ADD CantidadPaquetes int NOT NULL DEFAULT 1;
                    IF COL_LENGTH('Encomiendas', 'OficinaActual') IS NULL ALTER TABLE Encomiendas ADD OficinaActual nvarchar(80) NULL;
                    IF COL_LENGTH('Encomiendas', 'FechaLlegadaOficina') IS NULL ALTER TABLE Encomiendas ADD FechaLlegadaOficina datetime2 NULL;
                    IF COL_LENGTH('Encomiendas', 'DniEntregaValidado') IS NULL ALTER TABLE Encomiendas ADD DniEntregaValidado nvarchar(20) NULL;
                    IF COL_LENGTH('Encomiendas', 'UsuarioEntrega') IS NULL ALTER TABLE Encomiendas ADD UsuarioEntrega nvarchar(100) NULL;
                    IF COL_LENGTH('Encomiendas', 'CodigoConstanciaEntrega') IS NULL ALTER TABLE Encomiendas ADD CodigoConstanciaEntrega nvarchar(30) NULL;
                    IF COL_LENGTH('Encomiendas', 'EvidenciaEntregaFoto') IS NULL ALTER TABLE Encomiendas ADD EvidenciaEntregaFoto nvarchar(max) NULL;
                    IF COL_LENGTH('Buses', 'NumeroLicencia') IS NULL ALTER TABLE Buses ADD NumeroLicencia nvarchar(20) NULL;
                    IF COL_LENGTH('Buses', 'Marca') IS NULL ALTER TABLE Buses ADD Marca nvarchar(50) NULL DEFAULT 'Toyota';
                    IF COL_LENGTH('Usuarios', 'AgenciaAsignada') IS NULL ALTER TABLE Usuarios ADD AgenciaAsignada nvarchar(50) NULL;
                ");
            }
        }
        catch (Exception exTable)
        {
            var logger = services.GetRequiredService<ILogger<Program>>();
            logger.LogWarning(exTable, "Aviso verificando/creando tablas y columnas de base de datos");
        }

        _ = Task.Run(async () =>
        {
            try
            {
                using var bgScope = app.Services.CreateScope();
                var bgContext = bgScope.ServiceProvider.GetRequiredService<AppDbContext>();
                await GeneradorViajesService.AsegurarRutasOficialesAsync(bgContext);
                await GeneradorViajesService.AsegurarViajesParaFechaAsync(bgContext, DateTime.UtcNow.AddHours(-5).Date);
            }
            catch { }
        });
    }
    catch (Exception ex)
    {
        var logger = services.GetRequiredService<ILogger<Program>>();
        logger.LogError(ex, "Error durante la inicializacion o conexion con la base de datos.");
    }
}

app.Run();
