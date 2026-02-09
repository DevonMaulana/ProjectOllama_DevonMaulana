using OllamaSharp;
using OllamaSharp.Models;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;

var builder = WebApplication.CreateBuilder(args);

// --- KONFIGURASI KEAMANAN (JWT) ---
var secretKey = "KunciRahasiaDosenSayaYangSangatPanjang123!"; // Minimal 32 karakter
var key = Encoding.ASCII.GetBytes(secretKey);

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(key),
        ValidateIssuer = false,
        ValidateAudience = false
    };
});

builder.Services.AddAuthorization();

// --- PROTEKSI RATE LIMIT ---
builder.Services.AddRateLimiter(options =>
{
    options.AddFixedWindowLimiter("ChatPolicy", opt =>
    {
        opt.Window = TimeSpan.FromSeconds(10);
        opt.PermitLimit = 3;
        opt.QueueLimit = 0;
    });
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c => {
    // Menambahkan tombol 'Authorize' (Gembok) di Swagger
    c.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = Microsoft.OpenApi.Models.SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = Microsoft.OpenApi.Models.ParameterLocation.Header,
    });
    c.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement {
        {
            new Microsoft.OpenApi.Models.OpenApiSecurityScheme {
                Reference = new Microsoft.OpenApi.Models.OpenApiReference { Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            new string[] {}
        }
    });
});

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI();
app.UseAuthentication(); // Wajib di atas UseAuthorization
app.UseAuthorization();
app.UseRateLimiter();

// --- KONEKSI OLLAMA ---
var uri = new Uri("http://localhost:11434");
var ollama = new OllamaApiClient(uri);
ollama.SelectedModel = "gpt-oss:120b-cloud";

// --- ENDPOINT 1: LOGIN (Langkah 5) ---
app.MapPost("/login", (string user, string pass) =>
{
    // Contoh sederhana: username 'dosen' password 'rahasia'
    if (user == "dosen" && pass == "rahasia")
    {
        var tokenHandler = new JwtSecurityTokenHandler();
        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, user) }),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256Signature)
        };
        var token = tokenHandler.CreateToken(tokenDescriptor);
        return Results.Ok(new { token = tokenHandler.WriteToken(token) });
    }
    return Results.Unauthorized();
});

// --- ENDPOINT 2: CHAT (Sudah Terkunci) ---
app.MapPost("/chat", async (string pesan) =>
{
    try
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var response = "";
        var request = new GenerateRequest { Prompt = pesan, Stream = true };

        await foreach (var stream in ollama.GenerateAsync(request, cts.Token))
        {
            response += stream.Response;
        }
        return Results.Ok(new { jawaban = response });
    }
    catch (Exception ex) { return Results.Problem(ex.Message); }
})
.RequireAuthorization() // HANYA BISA DIAKSES JIKA SUDAH LOGIN
.RequireRateLimiting("ChatPolicy");
app.UseDefaultFiles(); // Biar otomatis baca index.html
app.UseStaticFiles();  // Biar bisa akses file di folder wwwroot
app.Run();