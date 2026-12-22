using System.Reflection;
using System.Xml.Linq;
using NetArchTest.Rules;

namespace Flt.IntegrationTests.Arquitectura;

/// <summary>BAS-01: la solución respeta las capas.</summary>
public class CapasTests
{
    private static readonly Assembly Domain = typeof(Flt.Domain.AssemblyMarker).Assembly;
    private static readonly Assembly Application = typeof(Flt.Application.AssemblyMarker).Assembly;

    private static readonly string[] Otras = ["Flt.Application", "Flt.Infrastructure", "Flt.Emails", "Flt.Api"];

    [Fact]
    public void Domain_no_depende_de_ningun_otro_proyecto()
    {
        var resultado = Types.InAssembly(Domain).ShouldNot().HaveDependencyOnAny(Otras).GetResult();

        Assert.True(resultado.IsSuccessful, Fallos(resultado));
        Assert.Empty(ProyectosReferenciados("Flt.Domain"));
    }

    [Fact]
    public void Application_depende_solo_de_Domain()
    {
        var resultado = Types.InAssembly(Application)
            .ShouldNot().HaveDependencyOnAny("Flt.Infrastructure", "Flt.Emails", "Flt.Api")
            .GetResult();

        Assert.True(resultado.IsSuccessful, Fallos(resultado));
        Assert.Equal(["Flt.Domain"], ProyectosReferenciados("Flt.Application"));
    }

    [Fact]
    public void Los_controladores_no_dependen_de_Infrastructure()
    {
        var api = typeof(Program).Assembly;

        var resultado = Types.InAssembly(api)
            .That().ResideInNamespace("Flt.Api.Controllers")
            .ShouldNot().HaveDependencyOn("Flt.Infrastructure")
            .GetResult();

        Assert.True(resultado.IsSuccessful, Fallos(resultado));
    }

    // NetArchTest no ve una referencia de proyecto que nadie usa todavía; el .csproj sí.
    private static string[] ProyectosReferenciados(string proyecto)
        => XDocument.Load(RutaCsproj(proyecto))
            .Descendants("ProjectReference")
            .Select(r => Path.GetFileNameWithoutExtension(((string)r.Attribute("Include")!).Replace('\\', '/')))
            .Order()
            .ToArray();

    private static string RutaCsproj(string proyecto)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Flt.slnx")))
            dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("No se encontró Flt.slnx."),
            "src", proyecto, proyecto + ".csproj");
    }

    private static string Fallos(TestResult r)
        => "Dependencias prohibidas: " + string.Join(", ", r.FailingTypeNames ?? []);
}
