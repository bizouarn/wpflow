using DocsSite;
using DocsSite.Docs;
using DocsSite.Playground;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");
builder.Services.AddSingleton<DocLibrary>();
builder.Services.AddSingleton<ExampleRunner>();
await builder.Build().RunAsync();
