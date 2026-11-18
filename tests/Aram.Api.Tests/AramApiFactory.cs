using Aram.Api.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Aram.Api.Tests;

// BaseApi also declares a public Program type, so the marker in Aram.Api's assembly
// tells WebApplicationFactory which application to boot.
public sealed class AramApiFactory : WebApplicationFactory<AramApiAssemblyMarker>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", "InMemory");
        builder.UseSetting("ConnectionStrings:Redis", "InMemory");
        builder.UseSetting("ConnectionStrings:Mongo", "InMemory");
        builder.UseSetting("Jwt:Key", "aram-integration-test-signing-key-0123456789");
    }
}
