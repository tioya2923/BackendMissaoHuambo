using DotNetEnv;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using MissaoBackend.Data;
using MissaoBackend.Utils;
using MissaoBackend.Models;
using MissaoBackend.Services;
using MissaoBackend.Seeds;

// Carrega variáveis do arquivo .env automaticamente
Env.Load();

var builder = WebApplication.CreateBuilder(args);

const string MyAllowSpecificOrigins = "_myAllowSpecificOrigins";

// --- CONFIGURAÇÃO DE SERVIÇOS ---

// CORS
builder.Services.AddCors(options =>
{
    options.AddPolicy(MyAllowSpecificOrigins, policy =>
    {
        policy.WithOrigins(
            "https://localhost:7170",
            "https://localhost:3000",
            "http://localhost:8081",
            "http://localhost:8082",
            "http://localhost:8084",
            "http://localhost:8085",
            "http://localhost:5173",
            "http://localhost:5180",
            "https://ndatava.onrender.com")
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

// DbContext + MySQL
builder.Services.AddDbContext<AppDbContext>(options =>
{
    var cs = Environment.GetEnvironmentVariable("DB_CONNECTION_STRING")
        ?? builder.Configuration.GetConnectionString("DefaultConnection");

    if (string.IsNullOrWhiteSpace(cs) || cs == "USE_ENVIRONMENT_VARIABLE")
        throw new InvalidOperationException(
            "DB_CONNECTION_STRING não está configurada. " +
            "Define a variável de ambiente no Render (ou no ficheiro .env local).");

    options.UseMySql(cs, new MySqlServerVersion(new Version(8, 0, 34)));
});

builder.Services.AddControllers();

// Respostas públicas de leitura (idiomas, tópicos, cânticos, catecismo, calendário) ficam 30 s em memória:
// a base de dados está longe e cada pedido custava ~1-2 s. Pedidos autenticados nunca são guardados.
builder.Services.AddMemoryCache();
builder.Services.AddOutputCache(o => o.AddPolicy("Leitura", b => b.Expire(TimeSpan.FromSeconds(30)).SetVaryByQuery("*")));
builder.Services.AddScoped<MissaoBackend.Services.ArmazenamentoService>();
builder.Services.AddEndpointsApiExplorer();

builder.Services.AddSwaggerGen(options =>
{
        // Dois controladores têm um tipo aninhado com o mesmo nome (ex.: DenunciarRequest): sem o nome completo o swagger.json dava erro 500.
        options.CustomSchemaIds(t => (t.FullName ?? t.Name).Replace("MissaoBackend.", "").Replace('+', '.'));

        options.SwaggerDoc("v1", new OpenApiInfo
        {
            Title = "Ndatava API",
            Version = "v1"
        });

        var securityScheme = new OpenApiSecurityScheme
        {
            Name = "Authorization",
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Description = "Insira o token no formato: Bearer {token}",
            Reference = new OpenApiReference
            {
                Type = ReferenceType.SecurityScheme,
                Id = "Bearer"
            }
        };

        options.AddSecurityDefinition("Bearer", securityScheme);
        options.AddSecurityRequirement(new OpenApiSecurityRequirement
        {
            { securityScheme, Array.Empty<string>() }
        });
});

// JWT Configuration
var jwtKey = Environment.GetEnvironmentVariable("JWT_KEY")
    ?? builder.Configuration["Jwt:Key"];
var jwtIssuer = Environment.GetEnvironmentVariable("JWT_ISSUER")
    ?? builder.Configuration["Jwt:Issuer"];
var jwtAudience = Environment.GetEnvironmentVariable("JWT_AUDIENCE")
    ?? builder.Configuration["Jwt:Audience"];

if (string.IsNullOrWhiteSpace(jwtKey) || jwtKey == "USE_ENVIRONMENT_VARIABLE")
    throw new InvalidOperationException(
        "JWT_KEY não está configurada. " +
        "Define a variável de ambiente no Render (ou no ficheiro .env local).");

var key = Encoding.UTF8.GetBytes(jwtKey);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            ValidIssuer = jwtIssuer,
            ValidAudience = jwtAudience,
            IssuerSigningKey = new SymmetricSecurityKey(key)
        };
    });

builder.Services.AddAuthorization(options =>
{
    // Administrador único da plataforma — gere o conteúdo religioso e modera as lojas
    options.AddPolicy("Gestor", p => p.RequireClaim("tipo", "gestor"));
    // Conta de loja parceira — gere os seus próprios produtos e encomendas
    options.AddPolicy("Loja", p => p.RequireClaim("tipo", "loja"));
});

// Lembrete mensal de apoio voluntário às lojas (a Ndatava não cobra comissão)
builder.Services.AddHostedService<MissaoBackend.Services.LembreteApoioService>();

var app = builder.Build();

// --- PIPELINE DE MIDDLEWARE ---

// A documentação da API só fica disponível em desenvolvimento: em produção não é preciso expor o mapa completo dos endpoints.
if (app.Environment.IsDevelopment() || Environment.GetEnvironmentVariable("SWAGGER_ATIVO") == "1")
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Ndatava API v1");
        c.RoutePrefix = "swagger";
    });
}

app.UseStaticFiles();
app.UseRouting();
app.UseCors(MyAllowSpecificOrigins);
app.UseOutputCache();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapGet("/", () => Results.Ok(new { status = "ok", service = "MissaoBackend" }));

// Política de privacidade em HTML simples (sem JavaScript): é o endereço para a Google Play e a App Store.
app.MapGet("/privacidade", (HttpContext ctx) =>
{
    ctx.Response.Headers.CacheControl = "public, max-age=3600";
    return Results.Content(MissaoBackend.Paginas.PoliticaDePrivacidade.Html, "text/html; charset=utf-8");
});

// --- MIGRATIONS E SEED DATA ---
using (var scope = app.Services.CreateScope())
{
    var migracoesAplicadas = false;
    try
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Console.WriteLine("→ Aplicando migrations...");
        // A base de dados é remota e pode demorar a responder ao arranque: tenta 3 vezes.
        // Se continuar sem funcionar, o arranque falha de propósito (o Render mantém a versão anterior a funcionar
        // em vez de pôr no ar um servidor sem base de dados).
        for (var tentativa = 1; ; tentativa++)
        {
            try { await db.Database.MigrateAsync(); migracoesAplicadas = true; break; }
            catch (Exception ex) when (tentativa < 3)
            {
                Console.WriteLine($"✗ Migrações falharam (tentativa {tentativa}/3): {ex.Message}");
                await Task.Delay(TimeSpan.FromSeconds(5 * tentativa));
            }
        }

        if (await db.Database.CanConnectAsync())
            Console.WriteLine("✓ Ligação à base de dados bem-sucedida!");

        // Seed Catecismo PT
        await CatecismoPtSeeder.SeedAsync(db);

        // Ordinário da Missa (tópico do Catecismo em Português, a seguir às Orações)
        await OrdinarioMissaSeeder.SeedAsync(db);

        // Imitação de Cristo (tópico do Catecismo em Português, a seguir ao Ordinário da Missa)
        await ImitacaoCristoPtSeeder.SeedAsync(db);

        // Seed Cânticos PT
        await CanticoPtSeeder.SeedAsync(db);
        await CanticosNovosSeeder.SeedAsync(db);

        // Seed Latim
        await CanticoLatSeeder.SeedAsync(db);
        await CatecismoLatSeeder.SeedAsync(db);

        // Seed Otchikwama (Ordem da Missa)
        await CatecismoOtcSeeder.SeedAsync(db);

        // Seed Catecismo e orações em Ngangela
        await CatecismoNgangelaSeeder.SeedAsync(db);

        // Imitação de Cristo (Catecismo em Umbundu, a seguir ao Elongiso)
        await ImitacaoCristoUmbSeeder.SeedAsync(db);

        // Seed Cânticos Kimbundu
        await CanticoKmbSeeder.SeedAsync(db);

        // Seed Cânticos Oshikwanhama
        await CanticoOtcSeeder.SeedAsync(db);

        // Seed Calendários Litúrgicos 2026 e 2027
        await Calendario2026Seeder.SeedAsync(db);
        await CalendarioSeeder.SeedAsync(db);

        // Seed Tópicos Umbundu
        if (!await db.TopicosUmb.AnyAsync())
        {
            // Só os tópicos de Português (IdiomaId 1): copiar também os dos outros idiomas repetia slugs
            // e fazia o arranque falhar numa base de dados nova.
            var topicosPt = await db.Topicos.Where(t => t.IdiomaId == 1).ToListAsync();
            foreach (var topicoPt in topicosPt)
            {
                db.TopicosUmb.Add(new TopicoUmb
                {
                    Nome = topicoPt.Nome,
                    Slug = topicoPt.Slug
                });
            }

            if (topicosPt.Count > 0)
            {
                await db.SaveChangesAsync();
                Console.WriteLine($"✓ {topicosPt.Count} tópicos copiados para Umbundu!");
            }
        }

        // Seed Gestor admin
        var adminEmail = Environment.GetEnvironmentVariable("ADMIN_EMAIL")
            ?? builder.Configuration["Admin:Email"];
        var adminPassword = Environment.GetEnvironmentVariable("ADMIN_PASSWORD")
            ?? builder.Configuration["Admin:Password"];

        if (string.IsNullOrWhiteSpace(adminEmail) || string.IsNullOrWhiteSpace(adminPassword))
            throw new InvalidOperationException("Admin email ou password não definidos.");

        var existingAdmin = await db.Gestores.FirstOrDefaultAsync(g => g.Email == adminEmail);
        if (existingAdmin == null)
        {
            db.Gestores.Add(new Gestor
            {
                Nome = "Administrador",
                Email = adminEmail,
                Password = PasswordHasher.Hash(adminPassword)
            });
            await db.SaveChangesAsync();
            Console.WriteLine($"✓ Administrador criado: {adminEmail}");
        }
        else if (!PasswordHasher.IsHashed(existingAdmin.Password))
        {
            // Migrar password em texto plano para hash
            existingAdmin.Password = PasswordHasher.Hash(existingAdmin.Password);
            await db.SaveChangesAsync();
            Console.WriteLine($"✓ Password do administrador migrada para hash.");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine("✗ Erro durante a inicialização: " + ex.Message);
        if (ex.InnerException != null)
            Console.WriteLine("Inner Exception: " + ex.InnerException.Message);
        // Sem migrações aplicadas o servidor respondia com erro a todos os pedidos: nesse caso o arranque falha de propósito.
        // Um problema só num seed de conteúdo é registado, mas não deita o site abaixo.
        if (!migracoesAplicadas) throw;
    }
}

app.Run();
