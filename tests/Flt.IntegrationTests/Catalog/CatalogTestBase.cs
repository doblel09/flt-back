using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Domain.Invoices;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Files;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Catalog;

/// <summary>Lo común del catálogo: peticiones con un rol, productos ficticios y fotos generadas en el momento.</summary>
public abstract class CatalogTestBase : FilesTestBase
{
    protected const string Panel = "/v1/panel/products";

    protected static Task<HttpResponseMessage> Send(Api api, HttpMethod method, string url, object? body = null, string? role = "Technician")
    {
        var request = new HttpRequestMessage(method, url);
        if (role is not null)
        {
            request.Headers.Add(Flt.IntegrationTests.Support.TestAuthHandler.RoleHeader, role);
            request.Headers.Add(Flt.IntegrationTests.Support.TestAuthHandler.UserHeader, "bbbbbbbb-0000-0000-0000-000000000002");
        }

        if (body is not null) request.Content = JsonContent.Create(body);
        return api.Client.SendAsync(request);
    }

    protected static async Task<string[]> Fields(HttpResponseMessage response)
        => (await Json(response)).GetProperty("data").GetProperty("fields").EnumerateArray().Select(e => e.GetString()!).ToArray();

    protected static Dictionary<string, object?> Body(string name = "Videoportero para casa", string category = "VideoIntercom", decimal price = 6500m, int stock = 8,
        bool isActive = true, Guid? brandId = null, string[]? propertyTypes = null, Guid[]? photoIds = null, string area = "Intercom") => new()
    {
        ["area"] = area, ["name"] = name, ["model"] = "KVM-100", ["category"] = area == "Intercom" ? category : null, ["brandId"] = brandId, ["price"] = price,
        ["stock"] = stock, ["installMinutes"] = area == "Intercom" ? 60 : 0, ["usage"] = area == "Intercom" ? null : "New", ["isActive"] = isActive, ["description"] = "Mira quién toca.", ["includes"] = "Pantalla y estación exterior",
        ["propertyTypes"] = propertyTypes ?? ["House"], ["photoIds"] = photoIds ?? [],
    };

    protected static async Task<JsonElement> CreateProduct(Api api, Dictionary<string, object?> body, string role = "Technician")
    {
        var response = await Send(api, HttpMethod.Post, Panel, body, role);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await Json(response);
    }

    protected static async Task<Guid> UploadPhoto(Api api, string role = "Technician")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/panel/files/product-photos") { Content = Form(Jpeg()) };
        request.Headers.Add(Flt.IntegrationTests.Support.TestAuthHandler.RoleHeader, role);
        var response = await api.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response)).GetProperty("id").GetGuid();
    }

    protected static async Task<Guid> BrandId(Api api, string name)
    {
        var brands = await Json(await Send(api, HttpMethod.Get, "/v1/panel/brands"));
        return brands.EnumerateArray().First(b => b.GetProperty("name").GetString() == name).GetProperty("id").GetGuid();
    }

    protected static async Task<T> Query<T>(Api api, Func<FltDbContext, Task<T>> query)
    {
        using var scope = api.Factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<FltDbContext>());
    }

    protected static async Task ConfigureNewEquipmentWarranty(Api api, int days)
    {
        var response = await Send(api, HttpMethod.Put, "/v1/panel/warranties",
            new { warranties = new[] { new { type = "NewEquipment", days, coverage = "defectos de fábrica", exclusions = (string?)null } } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    protected static Guid IdOf(JsonElement element) => element.GetProperty("id").GetGuid();

    protected static string[] Names(JsonElement list) => list.EnumerateArray().Select(p => p.GetProperty("name").GetString()!).ToArray();
}
