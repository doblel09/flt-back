using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

namespace Flt.IntegrationTests.Architecture;

/// <summary>
/// 028.9, END-12: ninguna ruta queda sin decidir. Cada acción de la API declara una política de acceso o <c>[AllowAnonymous]</c>
/// (en la acción, en su clase o en la base), y cada controlador del panel la declara a nivel de clase.
/// </summary>
public class RouteAccessTests
{
    private static readonly Assembly Api = typeof(Flt.Api.Controllers.HealthController).Assembly;

    private sealed record Endpoint(Type Controller, MethodInfo Method, string Route)
    {
        public string Name => $"{Controller.Name}.{Method.Name} ({Route})";
        public bool AllowsAnonymous => Method.GetCustomAttributes(true).Any(a => a is IAllowAnonymous) || Controller.GetCustomAttributes(true).Any(a => a is IAllowAnonymous);
        public bool HasPolicy => Method.GetCustomAttributes(true).Any(a => a is IAuthorizeData) || Controller.GetCustomAttributes(true).Any(a => a is IAuthorizeData);
    }

    private static string? ClassRoute(Type type) => type.GetCustomAttributes<RouteAttribute>(true).Select(r => r.Template).FirstOrDefault();

    private static IReadOnlyList<Endpoint> Actions()
    {
        var actions = new List<Endpoint>();
        foreach (var type in Api.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && typeof(ControllerBase).IsAssignableFrom(t)))
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                var verbs = method.GetCustomAttributes<HttpMethodAttribute>(true).ToList();
                if (verbs.Count == 0) continue;
                var template = verbs[0].Template ?? "";
                var route = template.StartsWith('/') || template.StartsWith("~/") ? template.TrimStart('~', '/') : string.Join('/', new[] { ClassRoute(type), template }.Where(s => !string.IsNullOrEmpty(s)));
                actions.Add(new Endpoint(type, method, route));
            }

        return actions;
    }

    [Fact]
    public void END_12_the_scan_finds_the_routes_of_the_api()
    {
        var actions = Actions();

        Assert.True(actions.Count > 100, $"Solo se encontraron {actions.Count} rutas: la prueba no está viendo los controladores.");
        Assert.Contains(actions, a => a.Route == "v1/health");
        Assert.Contains(actions, a => a.Route.StartsWith("v1/panel/pickup-points"));
        Assert.Contains(actions, a => a.Route.StartsWith("v1/bot/"));
    }

    [Fact]
    public void END_12_every_route_has_an_access_policy_or_an_explicit_AllowAnonymous()
    {
        var undecided = Actions().Where(a => !a.AllowsAnonymous && !a.HasPolicy).Select(a => a.Name).ToList();

        Assert.True(undecided.Count == 0, "Rutas sin política ni [AllowAnonymous]:\n" + string.Join('\n', undecided));
    }

    [Fact]
    public void END_12_every_panel_route_requires_a_policy_and_is_never_anonymous()
    {
        var wrong = Actions().Where(a => a.Route.StartsWith("v1/panel", StringComparison.Ordinal) && (!a.HasPolicy || a.AllowsAnonymous)).Select(a => a.Name).ToList();

        Assert.True(wrong.Count == 0, "Rutas del panel sin política o anónimas:\n" + string.Join('\n', wrong));
    }

    [Fact]
    public void END_12_every_controller_of_the_panel_declares_its_policy_at_class_level()
    {
        var wrong = Actions().Where(a => ClassRoute(a.Controller) is { } route && route.StartsWith("v1/panel", StringComparison.Ordinal))
            .Select(a => a.Controller)
            .Distinct()
            .Where(c => !c.GetCustomAttributes(true).Any(x => x is IAuthorizeData))
            .Select(c => c.Name)
            .ToList();

        Assert.True(wrong.Count == 0, "Controladores del panel sin política de clase:\n" + string.Join('\n', wrong));
    }
}
