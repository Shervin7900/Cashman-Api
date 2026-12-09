using Cashman.Api.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Cashman.Api.Tests;

// BaseApi also declares a public Program type, so the marker in Cashman.Api's assembly
// tells WebApplicationFactory which application to boot.
public sealed class CashmanApiFactory : WebApplicationFactory<CashmanApiAssemblyMarker>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", "InMemory");
        builder.UseSetting("ConnectionStrings:Redis", "InMemory");
        builder.UseSetting("ConnectionStrings:Mongo", "InMemory");
        builder.UseSetting("Jwt:Key", "cashman-integration-test-signing-key-0123456789");
    }
}
