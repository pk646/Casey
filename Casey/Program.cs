using Casey.Controllers;
using Casey.Scrapers;
using Casey.Scrapers.Browser;
using Casey.Scrapers.Tls;
using Casey.Serialization;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers(options => options.Filters.Add<ScrapingExceptionFilter>());
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

builder.Services.Configure<ScrapingOptions>(builder.Configuration.GetSection(ScrapingOptions.SectionName));
builder.Services.Configure<HotelScrapingOptions>(builder.Configuration.GetSection(HotelScrapingOptions.SectionName));
builder.Services.Configure<CsvOutputOptions>(builder.Configuration.GetSection(CsvOutputOptions.SectionName));

// Singleton so the one write lock inside it covers every request
builder.Services.AddSingleton<CsvFileSink>();

// The two targets need genuinely different tooling, so they share no transport.
builder.Services.AddSingleton<IPlaywrightSessionFactory, PlaywrightSessionFactory>();
builder.Services.AddScoped<CaseyScraper>();
builder.Services.AddScoped<HotelScraper>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else
{
    // Locally everything is plain http://localhost:5100, so redirecting would 307.
    app.UseHttpsRedirection();
}

app.UseAuthorization();

app.MapControllers();

app.Run();
