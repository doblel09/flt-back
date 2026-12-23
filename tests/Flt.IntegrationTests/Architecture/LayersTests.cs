using System.Reflection;
using System.Xml.Linq;
using NetArchTest.Rules;

namespace Flt.IntegrationTests.Architecture;

/// <summary>BAS-01: la solución respeta las capas.</summary>
public class LayersTests
{
    private static readonly Assembly Domain = typeof(Flt.Domain.AssemblyMarker).Assembly;
    private static readonly Assembly Application = typeof(Flt.Application.AssemblyMarker).Assembly;

    private static readonly string[] OtherProjects = ["Flt.Application", "Flt.Infrastructure", "Flt.Emails", "Flt.Api"];

    [Fact]
    public void Domain_does_not_depend_on_any_other_project()
    {
        var result = Types.InAssembly(Domain).ShouldNot().HaveDependencyOnAny(OtherProjects).GetResult();

        Assert.True(result.IsSuccessful, Failures(result));
        Assert.Empty(ReferencedProjects("Flt.Domain"));
    }

    [Fact]
    public void Application_depends_only_on_Domain()
    {
        var result = Types.InAssembly(Application)
            .ShouldNot().HaveDependencyOnAny("Flt.Infrastructure", "Flt.Emails", "Flt.Api")
            .GetResult();

        Assert.True(result.IsSuccessful, Failures(result));
        Assert.Equal(["Flt.Domain"], ReferencedProjects("Flt.Application"));
    }

    [Fact]
    public void Controllers_do_not_depend_on_Infrastructure()
    {
        var api = typeof(Program).Assembly;

        var result = Types.InAssembly(api)
            .That().ResideInNamespace("Flt.Api.Controllers")
            .ShouldNot().HaveDependencyOn("Flt.Infrastructure")
            .GetResult();

        Assert.True(result.IsSuccessful, Failures(result));
    }

    // NetArchTest no ve una referencia de proyecto que nadie usa todavía; el .csproj sí.
    private static string[] ReferencedProjects(string project)
        => XDocument.Load(CsprojPath(project))
            .Descendants("ProjectReference")
            .Select(r => Path.GetFileNameWithoutExtension(((string)r.Attribute("Include")!).Replace('\\', '/')))
            .Order()
            .ToArray();

    private static string CsprojPath(string project)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Flt.slnx")))
            dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("No se encontró Flt.slnx."),
            "src", project, project + ".csproj");
    }

    private static string Failures(TestResult r)
        => "Dependencias prohibidas: " + string.Join(", ", r.FailingTypeNames ?? []);
}
