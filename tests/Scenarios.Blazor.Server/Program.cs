using System.Globalization;
using Scenarios.Blazor.Server;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();

var app = builder.Build();
// The culture follows the language of the browser (that of the system otherwise): the circuit in French writes decimal commas.
var system = CultureInfo.CurrentCulture.Name is { Length: > 0 } name ? name : "en-US";
// Without the user's settings: a Windows in French may keep the decimal point, the test would prove nothing.
var localization = new RequestLocalizationOptions { CultureInfoUseUserOverride = false }.SetDefaultCulture(system)
    .AddSupportedCultures(system, "fr-FR").AddSupportedUICultures(system, "fr-FR");
app.UseRequestLocalization(localization);
app.UseStaticFiles();
app.UseAntiforgery();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode().AddAdditionalAssemblies(typeof(Scenarios.Blazor.SchemaEditor).Assembly);
app.Run();
