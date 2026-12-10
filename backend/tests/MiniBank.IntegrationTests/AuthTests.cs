using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using static MiniBank.IntegrationTests.ApiClient;

namespace MiniBank.IntegrationTests;

[Collection(MiniBankCollection.Name)]
public class AuthTests(MiniBankFactory factory)
{
    [Fact]
    public async Task Register_then_login_returns_a_token_that_opens_accounts_me()
    {
        var client = factory.CreateClient();
        var email = NewEmail();

        var register = await RegisterAsync(client, email);
        var login = await LoginAsync(client, email);
        var body = await login.Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body!.AccessToken);
        var me = await client.GetAsync("/accounts/me");

        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.True(body.ExpiresAt > DateTimeOffset.UtcNow);
        // 404 (no account yet) proves the token was accepted; 401 would mean it was not.
        Assert.Equal(HttpStatusCode.NotFound, me.StatusCode);
    }

    [Fact]
    public async Task Register_returns_the_new_user_id()
    {
        var response = await RegisterAsync(factory.CreateClient(), NewEmail());

        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, Guid>>();
        Assert.NotEqual(Guid.Empty, body!["userId"]);
    }

    [Fact]
    public async Task Register_fails_with_409_when_the_email_is_taken()
    {
        var client = factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);

        var second = await RegisterAsync(client, email);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Register_treats_email_case_and_spaces_as_the_same_email()
    {
        var client = factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);

        var second = await RegisterAsync(client, $"  {email.ToUpperInvariant()} ");

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Register_same_email_at_once_lets_exactly_one_win()
    {
        var email = NewEmail();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => RegisterAsync(factory.CreateClient(), email)));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(9, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Register_fails_with_400_when_the_password_is_shorter_than_8()
    {
        var response = await RegisterAsync(factory.CreateClient(), NewEmail(), password: "1234567");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Register_accepts_a_password_of_exactly_8()
    {
        var response = await RegisterAsync(factory.CreateClient(), NewEmail(), password: "12345678");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Theory]
    [InlineData("", "Name")]
    [InlineData("   ", "Name")]
    [InlineData("not-an-email", "Name")]
    [InlineData("a@test.dev", "")]
    [InlineData("a@test.dev", "   ")]
    public async Task Register_fails_with_400_for_a_blank_or_malformed_field(string email, string name)
    {
        if (email == "a@test.dev") email = NewEmail();

        var response = await RegisterAsync(factory.CreateClient(), email, name);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Login_gives_the_same_401_for_a_wrong_password_and_an_unknown_email()
    {
        var client = factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);

        var wrongPassword = await LoginAsync(client, email, "wrong-password");
        var unknownEmail = await LoginAsync(client, NewEmail());

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
        // Compare the problem body without traceId, which differs per request.
        static async Task<string> Body(HttpResponseMessage r)
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync())!.AsObject();
            node.Remove("traceId");
            return node.ToJsonString();
        }
        Assert.Equal(await Body(wrongPassword), await Body(unknownEmail));
    }

    [Theory]
    [InlineData("GET", "/accounts/me")]
    [InlineData("POST", "/accounts")]
    [InlineData("POST", "/accounts/me/deposits")]
    [InlineData("POST", "/accounts/me/withdrawals")]
    [InlineData("GET", "/accounts/me/statement")]
    public async Task Protected_endpoints_give_401_without_a_token(string method, string url)
    {
        var response = await factory.CreateClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Protected_endpoints_give_401_with_a_malformed_token()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not.a.jwt");

        var response = await client.GetAsync("/accounts/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_token_issued_like_the_real_ones_is_accepted()
    {
        // Control for the two tests below: same issuer, audience, key and lifetime as production tokens.
        var response = await GetMeWith(Issue(MiniBankFactory.SigningKey, DateTimeOffset.UtcNow));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode); // authenticated, no account yet
    }

    [Fact]
    public async Task Protected_endpoints_give_401_with_a_token_signed_by_another_key()
    {
        var response = await GetMeWith(Issue("another-key-that-is-at-least-32-characters-long", DateTimeOffset.UtcNow));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Protected_endpoints_give_401_with_an_expired_token()
    {
        var response = await GetMeWith(Issue(MiniBankFactory.SigningKey, DateTimeOffset.UtcNow.AddHours(-2)));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Register_rejects_an_email_longer_than_254_characters()
    {
        var email = new string('a', 250) + "@x.dev";

        var response = await factory.CreateClient().PostAsJsonAsync("/auth/register",
            new { email, name = "Long", password = "password123" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>A valid token in every way except the key and the issue time, which the tests vary.</summary>
    private static string Issue(string key, DateTimeOffset issuedAt)
    {
        var options = MiniBank.Api.Auth.JwtOptions.FromConfiguration(
            new Microsoft.Extensions.Configuration.ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:SigningKey"] = key })
                .Build());
        return options.Issue(Guid.NewGuid(), "Token Test", issuedAt).Token;
    }

    private async Task<HttpResponseMessage> GetMeWith(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.GetAsync("/accounts/me");
    }
}
