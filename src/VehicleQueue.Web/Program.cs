using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using VehicleQueue.Web;

WebApplicationOptions options = new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
    WebRootPath = "wwwroot",
};
WebApplicationBuilder builder = WebApplication.CreateBuilder(options);

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
});
builder.Services.AddSingleton<AppState>();

bool urlGiven = Environment.GetEnvironmentVariable("ASPNETCORE_URLS") != null
    || Environment.GetEnvironmentVariable("URLS") != null
    || args.Any(a => a.StartsWith("--urls", StringComparison.OrdinalIgnoreCase));
if (!urlGiven) builder.WebHost.UseUrls("http://localhost:5090");

WebApplication app = builder.Build();

// Turn the rule errors thrown by the queue and list code (bad lane, full queue, duplicate ID...) into 400 replies with a readable message.
app.Use(async (ctx, next) =>
{
    try { await next(); }
    catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is KeyNotFoundException || ex is IndexOutOfRangeException)
    {
        if (ctx.Response.HasStarted) throw;
        ctx.Response.Clear();
        ctx.Response.StatusCode = ex is KeyNotFoundException ? 404 : 400;
        string msg = Regex.Replace(ex.Message, @"\s*\(Parameter '[^']*'\)", "");
        await ctx.Response.WriteAsJsonAsync(new { error = msg });
    }
});

app.UseDefaultFiles();
// Never let the browser reuse an old copy of a page file. Another project that was served on this same address
// can leave files with the same names (app.js, core.js) in the browser cache, which breaks the pages.
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx => { ctx.Context.Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate"; },
});

AppState state = app.Services.GetRequiredService<AppState>();
Console.WriteLine("Vehicle Generation and Queue Management");
Console.WriteLine("Data folder: " + state.Store.DataDir);
if (state.LoadMessages.Length > 0) Console.WriteLine("[!] " + state.LoadMessages.TrimEnd());

NetworkApi.Map(app);
TrafficApi.Map(app);
SignalApi.Map(app);
DensityApi.Map(app);

app.Run();
