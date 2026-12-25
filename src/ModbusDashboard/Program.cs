using ModbusDashboard.Components;
using ModbusDashboard.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddSingleton<DeviceManager>();
builder.Services.AddHttpClient<AskService>(http => http.Timeout = TimeSpan.FromSeconds(90));

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// Start polling the default device as soon as the app starts.
app.Services.GetRequiredService<DeviceManager>();

app.Run();
