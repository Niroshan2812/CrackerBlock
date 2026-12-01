using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CrackerBlock.LicenseServer.Crypto;
using CrackerBlock.LicenseServer.Models;
using CrackerBlock.LicenseServer.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace CrackerBlock.LicenseServer.Tests;

public class LicenseApiIntegrationTests : IDisposable
{
    private const string TestHmacSecret = "TEST_HMAC_SECRET_99887766554433221100";
    private const string TestPayHereMerchantId = "1211149";
    private const string TestPayHereSecret = "TEST_PAYHERE_MERCHANT_SECRET_2026";
    private const string TestWebhookSlug = "secret-test-slug-9876543210";

    private readonly string _testDbPath;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly RequestHmacValidator _hmac;

    public LicenseApiIntegrationTests()
    {
        _testDbPath = Path.Combine(Path.GetTempPath(), $"cb_api_test_{Guid.NewGuid():N}.db");
        _hmac = new RequestHmacValidator(TestHmacSecret);

        Environment.SetEnvironmentVariable("CB_PRODUCTION_MODE", "false");
        Environment.SetEnvironmentVariable("CB_DB_PATH", _testDbPath);
        Environment.SetEnvironmentVariable("CB_SQLCIPHER_KEY", "Integration_Test_SqlCipher_Key_2026!");
        Environment.SetEnvironmentVariable("CB_REQUEST_HMAC_SECRET", TestHmacSecret);
        Environment.SetEnvironmentVariable("CB_KEY_HASH_PEPPER", "Integration_Test_Pepper_2026!");
        Environment.SetEnvironmentVariable("PAYHERE_MERCHANT_ID", TestPayHereMerchantId);
        Environment.SetEnvironmentVariable("PAYHERE_MERCHANT_SECRET", TestPayHereSecret);
        Environment.SetEnvironmentVariable("PAYHERE_WEBHOOK_SLUG", TestWebhookSlug);
        Environment.SetEnvironmentVariable("PAYHERE_SANDBOX", "true");

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseEnvironment("Development"));
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            try
            {
                if (File.Exists(_testDbPath + suffix)) File.Delete(_testDbPath + suffix);
            }
            catch { }
        }
    }

    private async Task<HttpResponseMessage> PostSignedAsync(string path, object payload)
    {
        var json = JsonSerializer.Serialize(payload);
        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var sig = _hmac.ComputeSignature("POST", path, ts, json);

        using var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        req.Headers.Add(RequestHmacValidator.TimestampHeader, ts);
        req.Headers.Add(RequestHmacValidator.SignatureHeader, sig);
        return await _client.SendAsync(req);
    }

    [Fact]
    public async Task StealthRoutes_Return404_ForUnknownPaths_UnsignedCalls_AndPublicAdminProbes()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/swagger")).StatusCode);

        // Unsigned call to /cb/v1/activate must return stealth 404
        var unsignedResp = await _client.PostAsJsonAsync("/cb/v1/activate", new ActivateRequest("CB-FAKE-FAKE-FAKE", "fp_v2:11111111.22222222.33333333.44444444.55555555", "PC", "n1"));
        Assert.Equal(HttpStatusCode.NotFound, unsignedResp.StatusCode);

        // Simulated non-admin public port call to /admin/stats must return stealth 404
        using var publicAdminProbe = new HttpRequestMessage(HttpMethod.Get, "/admin/stats");
        publicAdminProbe.Headers.Add("X-Simulate-Public-Port", "1");
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(publicAdminProbe)).StatusCode);
    }

    [Fact]
    public async Task FullLicenseLifecycle_Issue_Activate_DeviceCap_FuzzyHeartbeat_Transfer_Revoke()
    {
        // 1. Fetch pinned Ed25519 Public Key from localhost admin
        var pubKeyObj = await _client.GetFromJsonAsync<JsonElement>("/admin/public-key");
        var pinnedPubKey = pubKeyObj.GetProperty("publicKeyBase64").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(pinnedPubKey));

        // 2. Issue a 1-PC Lifetime license via localhost admin
        var issueResp = await _client.PostAsJsonAsync("/admin/licenses",
            new AdminCreateLicenseRequest("lifetime_1pc", "parent@srilanka.lk", "Bank Transfer #101"));
        issueResp.EnsureSuccessStatusCode();
        var issued = await issueResp.Content.ReadFromJsonAsync<AdminCreateLicenseResponse>();
        Assert.NotNull(issued);
        Assert.StartsWith("CB-", issued!.LicenseKey);

        // 3. Activate on PC #1 with signed request & verify Ed25519 signed response
        var pc1Fp = "fp_v2:aaaa1111.bbbb2222.cccc3333.dddd4444.eeee5555";
        var act1Resp = await PostSignedAsync("/cb/v1/activate", new ActivateRequest(issued.LicenseKey, pc1Fp, "Home-PC", "nonce-act-1"));
        act1Resp.EnsureSuccessStatusCode();
        var act1Env = await act1Resp.Content.ReadFromJsonAsync<SignedLeaseEnvelope>();
        Assert.NotNull(act1Env);
        Assert.True(Ed25519LicenseSigner.VerifyLease(act1Env!, pinnedPubKey));
        Assert.True(act1Env!.Lease.Valid);
        Assert.Equal("ACTIVE", act1Env.Lease.Status);
        Assert.Equal("nonce-act-1", act1Env.Lease.Nonce);
        Assert.NotNull(act1Env.Lease.LeaseUntilUtc);

        // 4. Attempting to activate on a SECOND PC must hit DEVICE_LIMIT_REACHED (signed!)
        var pc2Fp = "fp_v2:99991111.88882222.77773333.66664444.55555555";
        var act2Resp = await PostSignedAsync("/cb/v1/activate", new ActivateRequest(issued.LicenseKey, pc2Fp, "Second-PC", "nonce-act-2"));
        var act2Env = await act2Resp.Content.ReadFromJsonAsync<SignedLeaseEnvelope>();
        Assert.True(Ed25519LicenseSigner.VerifyLease(act2Env!, pinnedPubKey));
        Assert.False(act2Env!.Lease.Valid);
        Assert.Equal("DEVICE_LIMIT_REACHED", act2Env.Lease.Status);

        // 5. Heartbeat from PC #1 after an SSD upgrade (3-of-5 fuzzy match) succeeds & echoes new nonce
        var pc1UpgradedSsd = "fp_v2:aaaa1111.bbbb2222.cccc3333.ffffffff.eeeeeeee";
        var hbResp = await PostSignedAsync("/cb/v1/hb", new HeartbeatRequest(issued.LicenseKey, pc1UpgradedSsd, "nonce-hb-99", "2.0.0"));
        var hbEnv = await hbResp.Content.ReadFromJsonAsync<SignedLeaseEnvelope>();
        Assert.True(Ed25519LicenseSigner.VerifyLease(hbEnv!, pinnedPubKey));
        Assert.True(hbEnv!.Lease.Valid);
        Assert.Equal("nonce-hb-99", hbEnv.Lease.Nonce);

        // 6. Deactivate PC #1 to transfer license to PC #2
        var deactResp = await PostSignedAsync("/cb/v1/deactivate", new DeactivateRequest(issued.LicenseKey, pc1UpgradedSsd, "nonce-deact"));
        var deactEnv = await deactResp.Content.ReadFromJsonAsync<SignedLeaseEnvelope>();
        Assert.True(Ed25519LicenseSigner.VerifyLease(deactEnv!, pinnedPubKey));
        Assert.Equal("DEACTIVATED", deactEnv!.Lease.Status);

        // Now PC #2 activates cleanly!
        var act2AfterTransfer = await PostSignedAsync("/cb/v1/activate", new ActivateRequest(issued.LicenseKey, pc2Fp, "New-Laptop", "nonce-act-3"));
        var act2OkEnv = await act2AfterTransfer.Content.ReadFromJsonAsync<SignedLeaseEnvelope>();
        Assert.True(act2OkEnv!.Lease.Valid);

        // 7. Revoke license via localhost admin -> next heartbeat returns signed REVOKED
        var revokeResp = await _client.PostAsJsonAsync("/admin/revoke", new AdminRevokeRequest(issued.LicenseId, "Chargeback test"));
        revokeResp.EnsureSuccessStatusCode();

        var hbAfterRevoke = await PostSignedAsync("/cb/v1/hb", new HeartbeatRequest(issued.LicenseKey, pc2Fp, "nonce-hb-revoked"));
        var revEnv = await hbAfterRevoke.Content.ReadFromJsonAsync<SignedLeaseEnvelope>();
        Assert.True(Ed25519LicenseSigner.VerifyLease(revEnv!, pinnedPubKey));
        Assert.False(revEnv!.Lease.Valid);
        Assert.Equal("REVOKED", revEnv.Lease.Status);
    }

    [Fact]
    public async Task PayHere_CheckoutInit_And_Webhook_IssuesLicenseIdempotently_AndRejectsForgery()
    {
        // 1. Checkout Init computes official hash server-side
        var initResp = await _client.PostAsJsonAsync("/cb/v1/checkout-init", new CheckoutInitRequest("family_3pc", "mom@srilanka.lk"));
        initResp.EnsureSuccessStatusCode();
        var checkout = await initResp.Content.ReadFromJsonAsync<CheckoutInitResponse>();
        Assert.NotNull(checkout);
        Assert.Equal("7990.00", checkout!.AmountFormatted);
        Assert.Equal("LKR", checkout.Currency);
        Assert.Contains("sandbox.payhere.lk", checkout.CheckoutUrl);

        // 2. Wrong secret slug returns stealth 404
        var wrongSlug = await _client.PostAsync("/wh/wrong-slug/payhere", new FormUrlEncodedContent(new Dictionary<string, string>()));
        Assert.Equal(HttpStatusCode.NotFound, wrongSlug.StatusCode);

        // 3. Forged md5sig returns 400 BadRequest
        var forgedForm = new Dictionary<string, string>
        {
            ["merchant_id"] = TestPayHereMerchantId,
            ["order_id"] = checkout.OrderId,
            ["payment_id"] = "3200112233",
            ["payhere_amount"] = "7990.00",
            ["payhere_currency"] = "LKR",
            ["status_code"] = "2",
            ["custom_1"] = "family_3pc",
            ["custom_2"] = "mom@srilanka.lk",
            ["md5sig"] = "00000000000000000000000000000000"
        };
        var forgedResp = await _client.PostAsync($"/wh/{TestWebhookSlug}/payhere", new FormUrlEncodedContent(forgedForm));
        Assert.Equal(HttpStatusCode.BadRequest, forgedResp.StatusCode);

        // 4. Valid PayHere webhook issues license and records LKR 7,990 revenue
        var validSig = PayHereService.ComputeWebhookMd5Sig(TestPayHereMerchantId, checkout.OrderId, "7990.00", "LKR", "2", TestPayHereSecret);
        forgedForm["md5sig"] = validSig;

        var validResp = await _client.PostAsync($"/wh/{TestWebhookSlug}/payhere", new FormUrlEncodedContent(forgedForm));
        validResp.EnsureSuccessStatusCode();
        var validBody = await validResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.StartsWith("CB-", validBody.GetProperty("sandboxIssuedKey").GetString());

        // 5. Duplicate PayHere retry is accepted idempotently WITHOUT creating a second license/payment
        var retryResp = await _client.PostAsync($"/wh/{TestWebhookSlug}/payhere", new FormUrlEncodedContent(forgedForm));
        retryResp.EnsureSuccessStatusCode();
        var retryBody = await retryResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(retryBody.TryGetProperty("sandboxIssuedKey", out _));

        var stats = await _client.GetFromJsonAsync<AdminStatsResponse>("/admin/stats");
        Assert.NotNull(stats);
        Assert.Equal(1, stats!.TotalPayments);
        Assert.Equal(7990.00m, stats.TotalRevenueLkr);
        Assert.Equal(1, stats.ActiveLicenses);
    }

    [Fact]
    public async Task FeedbackSubmission_And_Ed25519SignedUpdateCheck_WorkEndToEnd()
    {
        var pubKeyObj = await _client.GetFromJsonAsync<JsonElement>("/admin/public-key");
        var pinnedPubKey = pubKeyObj.GetProperty("publicKeyBase64").GetString()!;

        // 1. Submit signed user feedback and read it back from localhost-only /admin/feedback
        var fbResp = await PostSignedAsync("/cb/v1/feedback",
            new FeedbackRequest("Feature Request", "Please add dark green theme!", "user@srilanka.lk", "2.0.0", "1306-8954", "Windows 11"));
        fbResp.EnsureSuccessStatusCode();

        var feedbackList = await _client.GetFromJsonAsync<List<FeedbackRecord>>("/admin/feedback");
        Assert.NotNull(feedbackList);
        Assert.Contains(feedbackList!, f => f.Message.Contains("dark green theme") && f.Category == "Feature Request");

        // 2. Check for updates on 2.0.0 before publishing 2.1.0 -> UpdateAvailable == false, Ed25519 verified
        var check1Resp = await PostSignedAsync("/cb/v1/update-check", new UpdateCheckRequest("2.0.0", "nonce-u1"));
        check1Resp.EnsureSuccessStatusCode();
        var check1Env = await check1Resp.Content.ReadFromJsonAsync<SignedUpdateEnvelope>();
        Assert.NotNull(check1Env);
        Assert.True(Ed25519LicenseSigner.VerifyRelease(check1Env!, pinnedPubKey));
        Assert.False(check1Env!.Release.UpdateAvailable);

        // 3. Publish v2.1.0 via localhost-only /admin/release -> UpdateAvailable == true with Ed25519 signature
        var pubResp = await _client.PostAsJsonAsync("/admin/release",
            new AdminPublishReleaseRequest("2.1.0", "https://crackerblock.com/dl/v2.1.0.exe", "abc123sha256", "Added Tor blocking & Sinhala polish", false));
        pubResp.EnsureSuccessStatusCode();

        var check2Resp = await PostSignedAsync("/cb/v1/update-check", new UpdateCheckRequest("2.0.0", "nonce-u2"));
        check2Resp.EnsureSuccessStatusCode();
        var check2Env = await check2Resp.Content.ReadFromJsonAsync<SignedUpdateEnvelope>();
        Assert.NotNull(check2Env);
        Assert.True(Ed25519LicenseSigner.VerifyRelease(check2Env!, pinnedPubKey));
        Assert.True(check2Env!.Release.UpdateAvailable);
        Assert.Equal("2.1.0", check2Env.Release.LatestVersion);
        Assert.Equal("nonce-u2", check2Env.Release.Nonce);
    }
}
