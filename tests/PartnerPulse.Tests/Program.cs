using System.Net.Http;
using System.IO;
using PartnerPulse.Helpers;
using PartnerPulse.Models;
using PartnerPulse.Services;
using PartnerPulse.ViewModels;

namespace PartnerPulse.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static int Main()
    {
        Run("SecureCredentialStore DPAPI round-trip", TestDpapiStore);
        Run("PartnerCenterApiClient ParseApplicationsJson", TestParseApplications);
        Run("PartnerCenterApiClient ParseAppAcquisitionsJson", TestParseAppAcquisitions);
        Run("PartnerCenterApiClient ParseInAppAcquisitionsJson", TestParseInAppAcquisitions);
        Run("PartnerCenterApiClient ParseReviewsJson", TestParseReviews);
        Run("CsvReportImporter Acquisitions and AddOns", TestCsvImporter);
        Run("DemoDataService multi-range snapshots", TestDemoData);
        Run("SmartCredentialParser JSON and key-value extraction", TestSmartCredentialParser);
        Run("MainViewModel first-run onboarding and transitions", TestMainViewModelOnboarding);
        Run("CredentialTransferCodec round-trip and checksum validation", TestTransferCodec);
        Run("AppUpdateParser newer-version and trusted-asset checks", TestAppUpdateParser);
        Run("ReleaseStatusParser submission ids, status and version", TestReleaseStatusParser);
        Run("MetricDeltaCalculator ignores rolling-window shrink", TestMetricDelta);
        Run("LocalizationService TR/EN keys match", TestLocalizationParity);
        Run("AudienceBuilder source split and demographics", TestAudience);
        Run("FetchDashboardAsync pagination, window slicing and visible endpoint failures", () => TestFetchPipelineAsync().GetAwaiter().GetResult());
        Run("ParseAppAcquisitionsJson accepts decimal and string quantities", TestDecimalQuantities);

        Console.WriteLine($"\nSummary: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.Error.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void TestDpapiStore()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"pp_test_{Guid.NewGuid():N}.dpapi");
        try
        {
            var store = new SecureCredentialStore(tempPath);
            var input = new PartnerCredentials
            {
                TenantId = "tenant-123",
                ClientId = "client-456",
                ClientSecret = "super-secret-value-!@#",
                ManualProductIds = "9MSQBZTPGWX6"
            };

            store.Save(input);
            Assert(store.HasSavedCredentials(), "Encrypted file should exist.");

            var rawBytes = File.ReadAllText(tempPath);
            Assert(!rawBytes.Contains("super-secret-value-!@#", StringComparison.Ordinal), "Saved DPAPI file must not contain plaintext secret.");

            var loaded = store.Load();
            Assert(loaded != null, "Loaded credentials must not be null.");
            Assert(loaded!.TenantId == input.TenantId, "TenantId mismatch.");
            Assert(loaded.ClientId == input.ClientId, "ClientId mismatch.");
            Assert(loaded.ClientSecret == input.ClientSecret, "ClientSecret mismatch.");
            Assert(loaded.ManualProductIds == input.ManualProductIds, "ManualProductIds mismatch.");

            store.Delete();
            Assert(!store.HasSavedCredentials(), "File should be deleted.");
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    private static void TestParseApplications()
    {
        const string json = """
        {
          "value": [
            {
              "id": "9MSQBZTPGWX6",
              "primaryName": "PrayerBar",
              "publisherName": "OOE CO",
              "firstPublishedDate": "2026-11-23T00:00:00Z",
              "lastPublishedApplicationSubmission": { "id": "11" }
            }
          ]
        }
        """;

        var apps = PartnerCenterApiClient.ParseApplicationsJson(json);
        Assert(apps.Count == 1, $"Expected 1 app, got {apps.Count}");
        Assert(apps[0].ProductId == "9MSQBZTPGWX6", "ProductId mismatch.");
        Assert(apps[0].DisplayName == "PrayerBar", "DisplayName mismatch.");
        Assert(apps[0].Status == "In Microsoft Store", $"Unexpected status: {apps[0].Status}");
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var url = req.RequestUri!.ToString();
            static HttpResponseMessage Ok(string body) => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) };
            if (url.Contains("oauth2/token")) return Task.FromResult(Ok("""{"access_token":"t","expires_in":3600}"""));
            if (url.Contains("page=2")) return Task.FromResult(Ok("""{"Value":[{"date":"2026-11-26","market":"TR","acquisitionQuantity":4}]}"""));
            if (url.Contains("appacquisitions") && url.Contains("groupby=date,market"))
                return Task.FromResult(Ok("""{"Value":[{"date":"2026-11-25","market":"TR","acquisitionQuantity":2},{"date":"2026-09-01","market":"TR","acquisitionQuantity":9}],"@nextLink":"/v1.0/my/analytics/appacquisitions?page=2"}"""));
            if (url.Contains("reviews")) return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError) { Content = new StringContent("{}") });
            return Task.FromResult(Ok("""{"Value":[]}"""));
        }
    }

    private static async Task TestFetchPipelineAsync()
    {
        var client = new PartnerCenterApiClient(new HttpClient(new FakeHandler()));
        var creds = new PartnerCredentials { TenantId = "t", ClientId = "c", ClientSecret = "s" };
        var snap = await client.FetchDashboardAsync(creds, "P1", "App", new DateOnly(2026, 11, 20), new DateOnly(2026, 11, 26));
        Assert(snap.TotalAcquisitions == 6, $"Both pages must be summed and the old row excluded; got {snap.TotalAcquisitions}.");
        Assert(snap.StatusNotice.Contains("Reviews"), "A failed optional endpoint must be reported, not shown as 0.");
        var wide = await client.FetchDashboardAsync(creds, "P1", "App", new DateOnly(2026, 9, 1), new DateOnly(2026, 11, 26));
        Assert(wide.TotalAcquisitions == 15, $"Wider range must come from the cached window; got {wide.TotalAcquisitions}.");
    }

    private static void TestDecimalQuantities()
    {
        var rows = PartnerCenterApiClient.ParseAppAcquisitionsJson("""{"Value":[{"date":"2026-12-01T00:00:00Z","acquisitionQuantity":3.0},{"date":"2026-12-02","acquisitionQuantity":"2"}]}""");
        Assert(rows.Sum(r => r.Quantity) == 5, "Decimal/string quantities must not be dropped.");
        Assert(rows[0].Date == new DateOnly(2026, 12, 1), "ISO timestamp must parse to its date.");
    }

    private static void TestParseAppAcquisitions()
    {
        const string json = """
        {
          "Value": [
            { "date": "2026-11-23", "market": "TR", "acquisitionType": "Free", "storeClient": "Microsoft Store (client)", "acquisitionQuantity": 2 },
            { "date": "2026-11-25", "market": "AU", "acquisitionType": "Free", "storeClient": "Microsoft Store (client)", "acquisitionQuantity": 3 },
            { "date": "2026-11-25", "market": "IN", "acquisitionType": "Free", "storeClient": "External web url", "acquisitionQuantity": 1 },
            { "date": "2026-11-26", "market": "TR", "acquisitionType": "Free", "storeClient": "Microsoft Store (client)", "acquisitionQuantity": 1 }
          ]
        }
        """;

        var rows = PartnerCenterApiClient.ParseAppAcquisitionsJson(json);
        Assert(rows.Count == 4, "Expected 4 acquisition rows.");

        var snap = PartnerCenterApiClient.BuildSnapshot(
            "9MSQBZTPGWX6",
            "PrayerBar",
            7,
            new DateOnly(2026, 11, 20),
            new DateOnly(2026, 11, 26),
            "Live Partner Center",
            rows,
            Array.Empty<InAppAcquisitionRow>(),
            Array.Empty<ReviewItem>(),
            0);

        Assert(snap.TotalAcquisitions == 7, $"Expected 7 total acquisitions, got {snap.TotalAcquisitions}");
        Assert(snap.FreeAcquisitions == 7, "Expected 7 free acquisitions.");
        Assert(snap.Markets.Count == 3, "Expected 3 markets.");
        Assert(snap.Markets[0].Count == 3, "Top market should have count 3.");
        Assert(snap.DailyAcquisitions.Count == 7, "Expected 7 daily points.");
    }

    private static void TestParseInAppAcquisitions()
    {
        const string json = """
        {
          "Value": [
            { "date": "2026-11-23", "inAppProductId": "9NTMQDF6DLKM", "inAppProductName": "pro_annual", "acquisitionType": "Subscription", "orderQuantity": 1, "purchasePriceUSDAmount": 2.01 },
            { "date": "2026-11-26", "inAppProductId": "9P043N2ZZ5XN", "inAppProductName": "pro_lifetime", "acquisitionType": "Durable", "orderQuantity": 1, "purchasePriceUSDAmount": 5.02 }
          ]
        }
        """;

        var rows = PartnerCenterApiClient.ParseInAppAcquisitionsJson(json);
        Assert(rows.Count == 2, "Expected 2 in-app rows.");

        var snap = PartnerCenterApiClient.BuildSnapshot(
            "9MSQBZTPGWX6",
            "PrayerBar",
            7,
            new DateOnly(2026, 11, 20),
            new DateOnly(2026, 11, 26),
            "Live Partner Center",
            Array.Empty<AppAcquisitionRow>(),
            rows,
            Array.Empty<ReviewItem>(),
            0);

        Assert(snap.TotalAddOnQuantity == 2, $"Expected 2 add-ons, got {snap.TotalAddOnQuantity}");
        Assert(snap.TotalAddOnRevenueUsd == 7.03m, $"Expected 7.03 USD, got {snap.TotalAddOnRevenueUsd}");
        Assert(snap.AddOns.Count == 2, "Expected 2 distinct add-ons.");
    }

    private static void TestParseReviews()
    {
        const string json = """
        {
          "Value": [
            { "id": "1", "date": "2026-11-23", "rating": 5, "reviewTitle": "Harika", "reviewText": "Çok hafif", "reviewerName": "Emir", "market": "TR", "packageVersion": "2.4.5.0", "isRevised": false },
            { "id": "2", "date": "2026-11-25", "rating": 4, "reviewTitle": "Good", "reviewText": "Works well", "reviewerName": "Alex", "market": "AU", "packageVersion": "2.4.5.0", "isRevised": true }
          ]
        }
        """;

        var reviews = PartnerCenterApiClient.ParseReviewsJson(json);
        Assert(reviews.Count == 2, "Expected 2 reviews.");

        var snap = PartnerCenterApiClient.BuildSnapshot(
            "9MSQBZTPGWX6",
            "PrayerBar",
            7,
            new DateOnly(2026, 11, 20),
            new DateOnly(2026, 11, 26),
            "Live Partner Center",
            Array.Empty<AppAcquisitionRow>(),
            Array.Empty<InAppAcquisitionRow>(),
            reviews,
            0);

        Assert(snap.AverageRating == 4.5, $"Expected 4.5 avg rating, got {snap.AverageRating}");
        Assert(snap.StarDistribution.First(s => s.Stars == 5).Count == 1, "Expected 1 five-star review.");
        Assert(snap.StarDistribution.First(s => s.Stars == 4).Count == 1, "Expected 1 four-star review.");
    }

    private static void TestCsvImporter()
    {
        const string acqCsv = """
        Date,Market,AcquisitionType,StoreClient,AcquisitionQuantity
        2026-11-23,"Turkey, TR",Free,Microsoft Store,2
        2026-11-25,Australia,Free,Microsoft Store,4
        """;

        var acqSnap = CsvReportImporter.ParseCsv(acqCsv, "Acquisitions");
        Assert(acqSnap.TotalAcquisitions == 6, $"Expected 6 CSV acquisitions, got {acqSnap.TotalAcquisitions}");
        Assert(acqSnap.Markets.Count == 2, "Expected 2 CSV markets.");

        const string addOnCsv = """
        Date;InAppProductName;OrderQuantity;PurchasePriceUSDAmount
        2026-11-23;pro_annual;1;2.01
        2026-11-26;pro_lifetime;1;5.02
        """;

        var addOnSnap = CsvReportImporter.ParseCsv(addOnCsv, "AddOns");
        Assert(addOnSnap.TotalAddOnQuantity == 2, $"Expected 2 add-on qty, got {addOnSnap.TotalAddOnQuantity}");
        Assert(addOnSnap.TotalAddOnRevenueUsd == 7.03m, $"Expected 7.03 USD, got {addOnSnap.TotalAddOnRevenueUsd}");
    }

    private static void TestDemoData()
    {
        var apps = DemoDataService.GetDemoApps();
        Assert(apps.Count >= 2, "Expected at least 2 demo apps.");

        foreach (var days in new[] { 7, 30, 90 })
        {
            var snap = DemoDataService.CreateSnapshot(apps[0].ProductId, days);
            Assert(snap.TotalAcquisitions > 0, $"Demo acquisitions empty for {days}d.");
            Assert(snap.DailyAcquisitions.Count == days, $"Expected {days} chart points.");
            Assert(snap.AddOns.Count > 0, "Expected demo add-ons.");
            Assert(snap.Reviews.Count > 0, "Expected demo reviews.");
        }
    }

    private static void TestSmartCredentialParser()
    {
        const string json = """
        {
          "tenant_id": "11111111-2222-3333-4444-555555555555",
          "appId": "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
          "password": "secret-from-json",
          "productIds": "9MSQBZTPGWX6"
        }
        """;

        var parsedJson = SmartCredentialParser.TryParse(json);
        Assert(parsedJson.Success, "JSON smart paste should succeed.");
        Assert(parsedJson.TenantId == "11111111-2222-3333-4444-555555555555", "JSON tenant mismatch.");
        Assert(parsedJson.ClientId == "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee", "JSON client mismatch.");
        Assert(parsedJson.ClientSecret == "secret-from-json", "JSON secret mismatch.");
        Assert(parsedJson.ProductIds == "9MSQBZTPGWX6", "JSON productIds mismatch.");
        Assert(SmartCredentialParser.IsValidGuid(parsedJson.TenantId), "Tenant GUID should be valid.");
        Assert(!SmartCredentialParser.IsValidGuid("not-a-guid"), "Invalid GUID should fail.");

        const string kv = """
        Tenant ID: 11111111-2222-3333-4444-555555555555
        Client ID = aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee
        Client Secret: my-kv-secret
        """;

        var parsedKv = SmartCredentialParser.TryParse(kv);
        Assert(parsedKv.Success, "KV smart paste should succeed.");
        Assert(parsedKv.ClientSecret == "my-kv-secret", "KV secret mismatch.");

        var errTr = SmartCredentialParser.FormatFriendlyAuthError("AADSTS7000215: Invalid client secret provided", AppLanguage.Tr);
        Assert(errTr.Contains("Secret", StringComparison.OrdinalIgnoreCase), "Friendly error should explain secret.");
    }

    private static void TestMainViewModelOnboarding()
    {
        var emptyPath = Path.Combine(Path.GetTempPath(), $"pp_empty_{Guid.NewGuid():N}.dpapi");
        var store = new SecureCredentialStore(emptyPath);
        var vm = new MainViewModel(store, new PartnerCenterApiClient());
        Assert(vm.ShowOnboarding, "First-run ViewModel with no saved creds should show onboarding.");
        Assert(vm.OnboardingStep == 1, "Initial onboarding step should be 1.");

        var (ok, secret) = vm.TrySmartPaste("Tenant ID: 11111111-2222-3333-4444-555555555555\nClient ID: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee\nClient Secret: abc");
        Assert(ok && secret == "abc", "ViewModel TrySmartPaste failed.");
        Assert(vm.IsTenantIdValid && vm.IsClientIdValid, "GUID validation properties should be true.");
        Assert(!vm.IsTenantIdVerified && !vm.IsClientIdVerified, "GUID format alone must not mark fields as verified.");

        vm.TestConnectionAsync(string.Empty).GetAwaiter().GetResult();
        Assert(!vm.HasTenantIdError && !vm.HasClientIdError && vm.HasClientSecretError, "Only missing Client Secret should be flagged.");
        Assert(vm.HasErrorMessage, "Missing secret should set ErrorMessage.");

        vm.EnterDemoDashboard();
        Assert(!vm.ShowOnboarding, "Entering demo dashboard should dismiss onboarding.");
        Assert(vm.Snapshot.TotalAcquisitions > 0, "Demo snapshot should load.");

        store.Save(new PartnerCredentials
        {
            TenantId = "11111111-2222-3333-4444-555555555555",
            ClientId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
            ClientSecret = "secret"
        });
        Assert(vm.HasSavedCredentials, "HasSavedCredentials should be true after saving.");

        vm.SignOutCommand.Execute(null);
        Assert(store.HasSavedCredentials(), "SignOutCommand must keep encrypted credentials on disk.");
        Assert(!vm.IsConnected, "SignOutCommand must clear live connected state.");

        vm.DisconnectCommand.Execute(null);
        Assert(!store.HasSavedCredentials(), "DisconnectCommand must permanently delete credentials.");
        var (active, totalMins, avgMins, sessions) = PartnerCenterApiClient.ParseUsageMetricsJson(
            """{"Value":[{"monthlyActiveDevices":10,"engagementDurationMinutes":125.5,"usageCount":42}]}""");
        Assert(active == 10 && Math.Abs(totalMins - 125.5) < 0.01 && sessions == 42 && avgMins > 12, "Usage metrics parsing failed.");
        var country = MarketNameResolver.FormatCountryName("TR");
        Assert(country.Contains("(TR)") && country.Length > 5, $"Expected full country name for TR, got '{country}'.");
        var failures = PartnerCenterApiClient.ParseFailureHitsJson(
            """{"Value":[{"failureName":"NullReferenceException","eventType":"Crash","osVersion":"Windows 11","packageVersion":"2.4.5.0","hitCount":3,"deviceCount":2}]}""");
        Assert(failures.Count == 1 && failures[0].HitCount == 3 && failures[0].DeviceCount == 2, "Failure hits parsing failed.");

        var (pv, fa, fi, fu) = PartnerCenterApiClient.ParseFunnelMetricsJson(
            """{"Value":[{"MetricType":"PageView","UserCount":"200"},{"MetricType":"Acquisition","UserCount":20},{"MetricType":"Install","UserCount":"18"},{"MetricType":"Usage","UserCount":12}]}""");
        Assert(pv == 200 && fa == 20 && fi == 18 && fu == 12, "Funnel metrics parsing failed.");
        var convSnap = new DashboardSnapshot { StorePageViews = 6, FunnelAcquisitions = 0, FunnelInstalls = 3, TotalAcquisitions = 11 };
        Assert(Math.Abs(convSnap.ConversionRatePercent - 50.0) < 0.01, $"Expected 50.0% funnel conversion, got {convSnap.ConversionRatePercent}.");

        var secondApp = vm.Products[1];
        vm.ToggleFavoriteProductCommand.Execute(secondApp);
        Assert(vm.Products[0] == secondApp && secondApp.IsFavorite, "ToggleFavoriteProductCommand must move favorited app to first position.");
        Assert(store.LoadFavoriteProductId() == secondApp.ProductId, "Favorite product ID must persist in store.");

        if (File.Exists(emptyPath)) File.Delete(emptyPath);
    }

    private static void TestTransferCodec()
    {
        var input = new PartnerCredentials
        {
            TenantId = "11111111-2222-3333-4444-555555555555",
            ClientId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
            ClientSecret = "secret~Value!123",
            ManualProductIds = "9MSQBZTPGWX6"
        };

        var code = CredentialTransferCodec.Encode(input);
        Assert(code.StartsWith("PP1.", StringComparison.Ordinal), "Code must start with PP1.");

        var ok = CredentialTransferCodec.TryDecode($"  {code[..10]}\n{code[10..]}  ", out var decoded, out var err);
        Assert(ok, $"Expected decode to succeed, got error: {err}");
        Assert(decoded.TenantId == input.TenantId, "TenantId mismatch.");
        Assert(decoded.ClientId == input.ClientId, "ClientId mismatch.");
        Assert(decoded.ClientSecret == input.ClientSecret, "ClientSecret mismatch.");
        Assert(decoded.ManualProductIds == input.ManualProductIds, "ManualProductIds mismatch.");

        var tampered = code[..^2] + (code[^2..] == "AA" ? "BB" : "AA");
        var badOk = CredentialTransferCodec.TryDecode(tampered, out _, out _);
        Assert(!badOk, "Tampered transfer code must fail checksum validation.");
    }

    private static void TestAppUpdateParser()
    {
        static string Json(string tag, string url, bool pre = false) =>
            $$"""{"tag_name":"{{tag}}","prerelease":{{(pre ? "true" : "false")}},"assets":[{"name":"PartnerPulse-android.apk","browser_download_url":"{{url}}","digest":"sha256:ABCDEF"}]}""";
        var good = "https://github.com/ooemir23/MS-PartnerPulse/releases/download/v1.0.3/PartnerPulse-android.apk";
        var current = new Version(1, 0, 2);

        var info = AppUpdateParser.ParseLatestRelease(Json("v1.0.3", good), current);
        Assert(info != null && info.Version == new Version(1, 0, 3), "Newer release must be detected.");
        Assert(info!.Sha256Hex == "abcdef", "Digest must be parsed and lower-cased.");
        Assert(AppUpdateParser.ParseLatestRelease(Json("v1.0.2", good), new Version(1, 0, 2, 0)) == null, "Same version must not update.");
        Assert(AppUpdateParser.ParseLatestRelease(Json("v1.0.1", good), current) == null, "Older version must not update.");
        Assert(AppUpdateParser.ParseLatestRelease(Json("v1.0.3", good, pre: true), current) == null, "Prerelease must be ignored.");
        Assert(AppUpdateParser.ParseLatestRelease(Json("v1.0.3", "https://evil.example/x.apk"), current) == null, "Untrusted URL must be rejected.");
    }

    private static void TestReleaseStatusParser()
    {
        var (pending, published) = ReleaseStatusParser.ParseApplication(
            """{"pendingApplicationSubmission":{"id":"P1"},"lastPublishedApplicationSubmission":{"id":"L1"}}""");
        Assert(pending == "P1" && published == "L1", "Submission ids must be parsed.");
        var (none, live) = ReleaseStatusParser.ParseApplication("""{"lastPublishedApplicationSubmission":{"id":"L1"}}""");
        Assert(none == null && live == "L1", "Missing pending submission must be null.");

        var (status, errors) = ReleaseStatusParser.ParseStatus(
            """{"status":"CertificationFailed","statusDetails":{"errors":[{"code":"x","details":"Bad manifest"}]}}""");
        Assert(status == "CertificationFailed" && errors.Count == 1 && errors[0] == "Bad manifest", "Status and errors must be parsed.");
        Assert(new ReleaseStatus { Status = status }.StateKey == "ReleaseStateFailed", "Failed status must map to the failed state.");
        Assert(new ReleaseStatus { Status = "Certification" }.StateKey == "ReleaseStateCertification", "Certification must map to its state.");
        Assert(new ReleaseStatus { Status = "Published" }.StateKey == "ReleaseStatePublished", "Published must map to its state.");

        var version = ReleaseStatusParser.ParseVersion("""{"applicationPackages":[{"version":"1.0.0.0"},{"version":"1.0.3.0"}]}""");
        Assert(version == "1.0.3.0", "Highest package version must win.");
    }

    private static void TestMetricDelta()
    {
        static DashboardSnapshot Snap(int[] acq, string[] reviewIds, int firstDay = 1)
        {
            var points = acq.Select((c, i) => new DailyMetricPoint { Date = new DateOnly(2026, 12, firstDay + i), Count = c }).ToList();
            return new DashboardSnapshot
            {
                DailyAcquisitions = points,
                Reviews = reviewIds.Select(id => new ReviewItem { Id = id }).ToList()
            };
        }

        // Day 1 (5 installs) leaves the window, day 4 appears with 2 installs: total drops 12 -> 9 but 2 are new.
        var before = MetricDeltaCalculator.CreateBaseline(Snap(new[] { 5, 4, 3 }, new[] { "r1" }));
        var after = Snap(new[] { 4, 3, 2 }, new[] { "r1", "r2" }, firstDay: 2);
        var delta = MetricDeltaCalculator.Compute(before, after);
        Assert(delta.NewAcquisitions == 2, $"Expected 2 new installs, got {delta.NewAcquisitions}.");
        Assert(delta.NewReviews == 1, $"Expected 1 new review, got {delta.NewReviews}.");

        var same = MetricDeltaCalculator.Compute(MetricDeltaCalculator.CreateBaseline(after), after);
        Assert(!same.Any, "Unchanged data must produce no alert.");
    }

    private static void TestLocalizationParity()
    {
        static HashSet<string> Keys(string field)
        {
            var dict = (Dictionary<string, string>)typeof(LocalizationService)
                .GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
            return dict.Keys.ToHashSet();
        }
        var tr = Keys("TrStrings");
        var en = Keys("EnStrings");
        var missingEn = tr.Except(en).ToList();
        var missingTr = en.Except(tr).ToList();
        Assert(missingEn.Count == 0, "Missing in EN: " + string.Join(", ", missingEn));
        Assert(missingTr.Count == 0, "Missing in TR: " + string.Join(", ", missingTr));
    }

    private static void TestAudience()
    {
        var acq = new[]
        {
            new AppAcquisitionRow { StoreClient = "Microsoft Store (web)", AcquisitionType = "Free", Quantity = 3 },
            new AppAcquisitionRow { StoreClient = "Microsoft Store (client)", AcquisitionType = "Free", Quantity = 6 },
            new AppAcquisitionRow { StoreClient = "Volume purchase by organizations", AcquisitionType = "Paid", Quantity = 1 }
        };
        var rows = AudienceBuilder.ParseRows(System.Text.Json.JsonDocument.Parse(
            """[{"date":"2026-12-01","ageGroup":"25-34","gender":"m","deviceType":"PC","acquisitionQuantity":4},{"date":"2026-12-01","ageGroup":"Unknown","gender":"Unknown","deviceType":"PC","acquisitionQuantity":6}]""")
            .RootElement.EnumerateArray());
        Assert(rows.Count == 2, "Audience rows must be parsed.");

        var summary = AudienceBuilder.Build(acq, rows);
        Assert(summary.Sources[0].Name == "SourceStoreApp" && summary.Sources[0].Count == 6, "Store app must lead the source split.");
        Assert(summary.Sources.Any(s => s.Name == "SourceWeb" && s.Count == 3), "Web acquisitions must be counted.");
        Assert(summary.Sources.Any(s => s.Name == "SourceVolume"), "Volume purchases must be separate.");
        Assert(Math.Abs(summary.Sources.Sum(s => s.SharePercent) - 100) < 0.01, "Shares must add up to 100%.");
        Assert(summary.Genders.Any(g => g.Name == "GenderMale" && g.Count == 4), "Gender codes must map to keys.");
        Assert(summary.AgeGroups.Any(g => g.Name == "UnknownLabel" && g.Count == 6), "Unknown age must be grouped.");
    }
}
