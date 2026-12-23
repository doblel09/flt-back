using System.Net;
using System.Text.Json;
using Flt.IntegrationTests.Support;

namespace Flt.IntegrationTests.Passwords;

/// <summary>USR-03 (gestionar usuarios) y USR-04 (desactivar corta el acceso).</summary>
public class UserAdminTests
{
    private static async Task<AuthClient> AdminAsync(AuthApp app)
    {
        await app.EnrollAsync(app.Administrator);
        return await app.SignInAsync(app.Administrator);
    }

    private static async Task<Guid> IdOf(AuthApp app, TestUser user) => (await app.FindUserAsync(user)).Id;

    private static Task<HttpResponseMessage> SetStatus(AuthClient client, Guid id, bool active)
        => client.PutAsync($"/v1/panel/users/{id}/status", new { isActive = active });

    // --- listar -------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_administrator_lists_the_three_users_with_their_state_and_who_is_current()
    {
        using var app = await AuthApp.StartAsync();
        await app.UpdateUserAsync(app.Salesperson, u => u.IsActive = false);
        var admin = await AdminAsync(app);

        var response = await admin.GetAsync("/v1/panel/users");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var users = (await AuthClient.Json(response)).EnumerateArray().ToList();
        Assert.Equal(["Administrator", "Technician", "Salesperson"], users.Select(u => u.GetProperty("role").GetString()));
        Assert.Equal([true, false, false], users.Select(u => u.GetProperty("isCurrent").GetBoolean()));
        Assert.Equal([true, true, false], users.Select(u => u.GetProperty("isActive").GetBoolean()));
        Assert.Equal([ApiFactory.AdministratorEmail, ApiFactory.TechnicianEmail, ApiFactory.SalespersonEmail], users.Select(u => u.GetProperty("email").GetString()));
        Assert.All(users, u => Assert.False(string.IsNullOrWhiteSpace(u.GetProperty("name").GetString())));
        Assert.All(users, u => Assert.Equal(6, u.EnumerateObject().Count())); // id, name, email, role, isActive, isCurrent
    }

    [Fact]
    public async Task The_list_never_exposes_secrets()
    {
        using var app = await AuthApp.StartAsync();
        var admin = await AdminAsync(app);

        var body = await (await admin.GetAsync("/v1/panel/users")).Content.ReadAsStringAsync();

        foreach (var forbidden in new[] { "passwordHash", "securityStamp", "secret", "lockout", "totp", "concurrency" })
            Assert.DoesNotContain(forbidden, body, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Technician")]
    [InlineData("Salesperson")]
    public async Task Only_the_administrator_can_list_or_change_users(string role)
    {
        using var app = await AuthApp.StartAsync();
        var user = role == "Technician" ? app.Technician : app.Salesperson;
        await app.EnrollAsync(user);
        var client = await app.SignInAsync(user);
        var id = await IdOf(app, app.Salesperson);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/v1/panel/users")).StatusCode);
        var change = await SetStatus(client, id, false);
        Assert.Equal(HttpStatusCode.Forbidden, change.StatusCode);
        Assert.Equal("ACCESO_DENEGADO", await AuthClient.ErrorCode(change));
        Assert.True((await app.FindUserAsync(app.Salesperson)).IsActive);
    }

    [Fact]
    public async Task Without_a_session_the_routes_answer_401()
    {
        using var app = await AuthApp.StartAsync();
        var id = await IdOf(app, app.Technician);

        Assert.Equal(HttpStatusCode.Unauthorized, (await app.NewClient().GetAsync("/v1/panel/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SetStatus(app.NewClient(), id, false)).StatusCode);
    }

    // --- desactivar y activar -----------------------------------------------------------------------------

    [Fact]
    public async Task Deactivating_a_user_blocks_their_sign_in_and_activating_restores_it()
    {
        using var app = await AuthApp.StartAsync();
        var admin = await AdminAsync(app);
        var id = await IdOf(app, app.Technician);

        var off = await SetStatus(admin, id, false);

        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var item = await AuthClient.Json(off);
        Assert.False(item.GetProperty("isActive").GetBoolean());
        Assert.Equal(ApiFactory.TechnicianEmail, item.GetProperty("email").GetString());
        var blocked = await app.LoginAsync(app.NewClient(), app.Technician);
        Assert.Equal(HttpStatusCode.Unauthorized, blocked.StatusCode);
        Assert.Equal("CREDENCIALES_INVALIDAS", await AuthClient.ErrorCode(blocked));

        var on = await SetStatus(admin, id, true);

        Assert.True((await AuthClient.Json(on)).GetProperty("isActive").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await app.LoginAsync(app.NewClient(), app.Technician)).StatusCode);
    }

    [Fact]
    public async Task USR_04_a_session_that_was_open_stops_working_at_once()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var technician = await app.SignInAsync(app.Technician);
        Assert.Equal(HttpStatusCode.OK, (await technician.GetAsync("/test/intercom")).StatusCode);
        var admin = await AdminAsync(app);

        await SetStatus(admin, await IdOf(app, app.Technician), false);

        Assert.Equal(HttpStatusCode.Unauthorized, (await technician.GetAsync("/test/intercom")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await technician.GetAsync("/v1/auth/session")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await technician.PostAsync("/v1/auth/refresh")).StatusCode);
    }

    [Fact]
    public async Task USR_04_after_activating_again_the_old_session_stays_closed_and_a_new_one_opens()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var old = await app.SignInAsync(app.Technician);
        var admin = await AdminAsync(app);
        var id = await IdOf(app, app.Technician);
        await SetStatus(admin, id, false);

        await SetStatus(admin, id, true);

        Assert.Equal(HttpStatusCode.Unauthorized, (await old.GetAsync("/v1/auth/session")).StatusCode);
        var fresh = await app.SignInAsync(app.Technician);
        Assert.Equal(HttpStatusCode.OK, (await fresh.GetAsync("/v1/auth/session")).StatusCode);
    }

    [Fact]
    public async Task Changing_to_the_state_it_already_has_is_fine_and_changes_nothing()
    {
        using var app = await AuthApp.StartAsync();
        var admin = await AdminAsync(app);
        var id = await IdOf(app, app.Technician);

        var active = await SetStatus(admin, id, true);
        await SetStatus(admin, id, false);
        var inactiveAgain = await SetStatus(admin, id, false);

        Assert.Equal(HttpStatusCode.OK, active.StatusCode);
        Assert.Equal(HttpStatusCode.OK, inactiveAgain.StatusCode);
        Assert.False((await app.FindUserAsync(app.Technician)).IsActive);
    }

    [Fact]
    public async Task Deactivating_one_user_does_not_touch_the_others()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Salesperson);
        var salesperson = await app.SignInAsync(app.Salesperson);
        var admin = await AdminAsync(app);

        await SetStatus(admin, await IdOf(app, app.Technician), false);

        Assert.Equal(HttpStatusCode.OK, (await salesperson.GetAsync("/v1/auth/session")).StatusCode);
        Assert.True((await app.FindUserAsync(app.Salesperson)).IsActive);
    }

    // --- el administrador ---------------------------------------------------------------------------------

    [Fact]
    public async Task USR_03_the_administrator_cannot_be_deactivated_not_even_by_themselves()
    {
        using var app = await AuthApp.StartAsync();
        var admin = await AdminAsync(app);
        var id = await IdOf(app, app.Administrator);

        var response = await SetStatus(admin, id, false);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await AuthClient.Json(response);
        Assert.Equal("ADMINISTRADOR_NO_DESACTIVABLE", body.GetProperty("code").GetString());
        Assert.Contains("administrador", body.GetProperty("message").GetString());
        Assert.True((await app.FindUserAsync(app.Administrator)).IsActive);
        // Su sesión sigue viva.
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/v1/auth/session")).StatusCode);
    }

    [Fact]
    public async Task Activating_the_administrator_is_accepted_because_it_is_already_active()
    {
        using var app = await AuthApp.StartAsync();
        var admin = await AdminAsync(app);

        var response = await SetStatus(admin, await IdOf(app, app.Administrator), true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // --- datos inválidos ----------------------------------------------------------------------------------

    [Fact]
    public async Task An_unknown_user_answers_404_with_its_code()
    {
        using var app = await AuthApp.StartAsync();
        var admin = await AdminAsync(app);

        var response = await SetStatus(admin, Guid.NewGuid(), false);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("USUARIO_NO_ENCONTRADO", await AuthClient.ErrorCode(response));
    }

    [Fact]
    public async Task A_body_without_the_state_is_rejected()
    {
        using var app = await AuthApp.StartAsync();
        var admin = await AdminAsync(app);
        var id = await IdOf(app, app.Technician);

        var response = await admin.PutAsync($"/v1/panel/users/{id}/status", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await app.FindUserAsync(app.Technician)).IsActive);
    }

    [Fact]
    public async Task The_error_messages_are_in_spanish_with_a_fixed_code()
    {
        using var app = await AuthApp.StartAsync();
        var admin = await AdminAsync(app);

        var body = await AuthClient.Json(await SetStatus(admin, Guid.NewGuid(), true));

        Assert.Equal(JsonValueKind.String, body.GetProperty("code").ValueKind);
        Assert.Equal("No se encontró ese usuario.", body.GetProperty("message").GetString());
    }
}
