using DevExpress.DataAccess.Json;
using DevExpress.XtraReports.Parameters;
using DevExpress.XtraReports.UI;
using DXApplication1.Data;
using DXApplication1.Models;
using DXApplication1.PredefinedReports;
using Microsoft.AspNetCore.WebUtilities;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace DXApplication1.Services
{
    public class CustomReportStorageWebExtension : DevExpress.XtraReports.Web.Extensions.ReportStorageWebExtension
    {
        protected ReportDbContext DbContext { get; set; }
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly string _learnersEndpoint;
        private readonly string _bearerToken;

        public CustomReportStorageWebExtension(
            ReportDbContext dbContext,
            IHttpClientFactory httpClientFactory,
            Microsoft.Extensions.Configuration.IConfiguration configuration)
        {
            DbContext = dbContext;
            _httpClientFactory = httpClientFactory;
            _learnersEndpoint = configuration["SimsApi:LearnersSearchEndpoint"]
                ?? "https://apisql-dev.learners.sims.co.uk/api/v6/data-export/learners-search";
            _bearerToken = configuration["SimsApi:BearerToken"] ?? string.Empty;
        }

        public override bool CanSetData(string url) => true;

        public override bool IsValidUrl(string url) => true;

        public override byte[] GetData(string url)
        {
            Log($"GetData: {url}");

            // URL format: "ReportName__id1,id2,id3" (viewer) or just "ReportName" (designer).
            string? rawIds = null;
            string reportName;
            const string sep = "__";
            var sepIndex = url.IndexOf(sep);
            if (sepIndex >= 0)
            {
                reportName = url.Substring(0, sepIndex);
                rawIds = Uri.UnescapeDataString(url.Substring(sepIndex + sep.Length));
            }
            else
            {
                reportName = url;
            }

            byte[] bytes;
            var reportData = DbContext.Reports.FirstOrDefault(x => x.Name == reportName);
            if (reportData != null)
                bytes = EnsureIdsParameter(reportData.LayoutData);
            else if (ReportsFactory.Reports.ContainsKey(reportName))
            {
                using var ms = new MemoryStream();
                using XtraReport report = ReportsFactory.Reports[reportName]();
                report.SaveLayoutToXml(ms);
                bytes = EnsureIdsParameter(ms.ToArray());
            }
            else
                throw new DevExpress.XtraReports.Web.ClientControls.FaultException(
                    string.Format("Could not find report ''{0}''.", reportName));

            if (rawIds == null)
            {
                Log("GetData: no IDs in URL - returning layout bytes for designer");
                return bytes;
            }

            Log($"GetData: IDs=''{rawIds}'' - injecting live data");
            return InjectLiveData(bytes, rawIds).GetAwaiter().GetResult();
        }

        private async Task<byte[]> InjectLiveData(byte[] bytes, string rawIds)
        {
            var json = await FetchApiJson(rawIds);

            using var report = new XtraReport();
            using var inMs = new MemoryStream(bytes);
            report.LoadLayoutFromXml(inMs);

            var jsonDs = FindJsonDataSource(report);
            if (jsonDs != null)
            {
                Log($"InjectLiveData: replacing JsonDataSource ''{jsonDs.Name}''");
                jsonDs.JsonSource = new CustomJsonSource(json);
                await jsonDs.FillAsync();
            }
            else
            {
                Log("InjectLiveData: WARNING - no JsonDataSource found");
            }

            // IDs already resolved via URL - hide parameter panel in the viewer.
            if (report.Parameters["userId"] is { } p)
                p.Visible = false;

            using var outMs = new MemoryStream();
            report.SaveLayoutToXml(outMs);
            return outMs.ToArray();
        }

        // rawIds is either:
        //   "b64_<base64url>" — stateless token encoded client-side (viewer, k8s-safe)
        //   "guid1,guid2"     — comma-separated typed in designer preview parameter panel
        private async Task<string> FetchApiJson(string rawIds)
        {

            string[] ids;
            const string b64Prefix = "b64_";
            if (rawIds.StartsWith(b64Prefix, StringComparison.Ordinal))
            {
                ids = DecodeBase64UrlIds(rawIds.Substring(b64Prefix.Length));
                Log($"FetchApiJson: base64url token decoded to {ids.Length} IDs");
            }
            else
            {
                ids = rawIds
                    .Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => x.Trim('"', '\'', ' '))  // strip stray quotes
                    .Where(x => x.Length > 0)
                    .ToArray();
            }

            if (ids.Length == 0)
            {
                Log("FetchApiJson: no IDs provided");
                return "[]";
            }

            Log($"FetchApiJson: POST learners-search for {ids.Length} ID(s)");

            var client = _httpClientFactory.CreateClient();
            client.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _bearerToken);

            var body = new
            {
                pageNumber = 1,
                pageSize = 500,
                learnerExternalIds = ids,
                sortBy = "PreferredSurname",
                sortDirection = "ASC"
            };

            var requestJson = JsonSerializer.Serialize(body);
            Log($"FetchApiJson: request body = {requestJson}");

            var response = await client.PostAsJsonAsync(_learnersEndpoint, body);

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync();
                Log($"FetchApiJson: ERROR {(int)response.StatusCode} - {errorBody}");
                response.EnsureSuccessStatusCode(); // rethrow
            }
            var rawJson = await response.Content.ReadAsStringAsync();
            Log($"FetchApiJson: raw response {rawJson.Length} chars");

            // Extract payload.learners and restructure into domain-grouped nested objects
            // so report fields mirror the same hierarchy shown in the designer field list.
            var root = JsonSerializer.Deserialize<JsonElement>(rawJson);
            if (root.TryGetProperty("payload", out var payload) &&
                payload.TryGetProperty("learners", out var learners))
            {
                var nested = TransformLearnersToNestedJson(learners);
                Log($"FetchApiJson: transformed {learners.GetArrayLength()} learners to nested structure");
                return nested;
            }

            Log("FetchApiJson: WARNING - payload.learners not found, returning raw response");
            return rawJson;
        }

        // Maps each flat SIMS learner to domain-grouped nested objects.
        // The nesting must match the sample JSON in ReportingControllers.cs exactly
        // so designer field paths resolve correctly at runtime.
        // To add a new domain (e.g. attendance from a separate API), add its section here.
        private static string TransformLearnersToNestedJson(JsonElement learnersArray)
        {
            var result = learnersArray.EnumerateArray().Select(l => new
            {
                identity = new
                {
                    learnerExternalId = Str(l, "learnerExternalId"),
                    preferredName     = Str(l, "preferredName"),
                    preferredForename = Str(l, "preferredForename"),
                    preferredSurname  = Str(l, "preferredSurname"),
                    legalName         = Str(l, "legalName"),
                    legalForename     = Str(l, "legalForename"),
                    legalSurname      = Str(l, "legalSurname")
                },
                personal = new
                {
                    dateOfBirth               = Str(l, "dateOfBirth"),
                    gender                    = Str(l, "gender"),
                    personalPronoun           = Str(l, "personalPronoun"),
                    englishAdditionalLanguage = Bool(l, "englishAdditionalLanguage"),
                    imagePath                 = Str(l, "imagePath")
                },
                enrollment = new
                {
                    admissionNumber  = Str(l, "admissionNumber"),
                    admissionDate    = Str(l, "admissionDate"),
                    leavingDate      = Str(l, "leavingDate"),
                    onRollState      = Str(l, "onRollState"),
                    enrollmentStatus = Str(l, "enrollmentStatus")
                }
                // TODO: add attendance = ... and assessment = ... here
                // when those domain API endpoints are integrated
            }).ToList();

            return JsonSerializer.Serialize(result);
        }

        private static string? Str(JsonElement el, string prop) =>
            el.TryGetProperty(prop, out var v) && v.ValueKind != JsonValueKind.Null
                ? v.GetString() : null;

        private static bool Bool(JsonElement el, string prop) =>
            el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.True;

        // Decodes a base64url token produced by the client.
        // IDs are pipe-delimited UTF-8 text — works for integers, GUIDs, or any string ID.
        private static string[] DecodeBase64UrlIds(string token)
        {
            var base64 = token.Replace('-', '+').Replace('_', '/');
            var pad = (4 - base64.Length % 4) % 4;
            base64 += new string('=', pad);
            var bytes = Convert.FromBase64String(base64);
            return System.Text.Encoding.UTF8.GetString(bytes)
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(id => id.Trim('"', '\'', ' '))  // strip stray quotes from pasted input
                .Where(id => id.Length > 0)
                .ToArray();
        }

        private static JsonDataSource? FindJsonDataSource(XtraReport report)
        {
            if (report.DataSource is JsonDataSource root) return root;
            foreach (Band band in report.Bands)
                foreach (XRControl control in band.Controls)
                    if (control is XtraReport sub && sub.DataSource is JsonDataSource subDs)
                        return subDs;
            return null;
        }

        private static byte[] EnsureIdsParameter(byte[] bytes)
        {
            using var report = new XtraReport();
            using var inMs = new MemoryStream(bytes);
            report.LoadLayoutFromXml(inMs);

            if (report.Parameters["userId"] != null)
                return bytes;

            report.Parameters.Add(new Parameter
            {
                Name = "userId",
                Description = "ID(s) - comma-separated for multiple (e.g. 1,2,3)",
                Type = typeof(string),
                Visible = true
            });

            using var outMs = new MemoryStream();
            report.SaveLayoutToXml(outMs);
            return outMs.ToArray();
        }

        public override Dictionary<string, string> GetUrls()
        {
            return DbContext.Reports
                .ToList()
                .Select(x => x.Name)
                .Union(ReportsFactory.Reports.Select(x => x.Key))
                .ToDictionary<string, string>(x => x);
        }

        public override void SetData(XtraReport report, string url)
        {
            using var stream = new MemoryStream();
            report.SaveLayoutToXml(stream);
            var reportData = DbContext.Reports.FirstOrDefault(x => x.Name == url);
            if (reportData == null)
                DbContext.Reports.Add(new ReportItem { Name = url, LayoutData = stream.ToArray() });
            else
                reportData.LayoutData = stream.ToArray();
            DbContext.SaveChanges();
        }

        public override string SetNewData(XtraReport report, string defaultUrl)
        {
            SetData(report, defaultUrl);
            return defaultUrl;
        }

        public override async Task AfterGetDataAsync(string url, XtraReport report)
        {
            Log($"AfterGetDataAsync: url=''{url}''");

            if (!string.IsNullOrEmpty(url))
            {
                Log("AfterGetDataAsync: viewer - skip (injected in GetData)");
                return;
            }

            var rawIds = report.Parameters["userId"]?.Value?.ToString();
            Log($"AfterGetDataAsync: designer preview, ids=''{rawIds}''");

            if (string.IsNullOrEmpty(rawIds))
            {
                Log("AfterGetDataAsync: no IDs entered - keeping sample data");
                return;
            }

            var jsonDs = FindJsonDataSource(report);
            if (jsonDs == null)
            {
                Log("AfterGetDataAsync: WARNING - no JsonDataSource in report");
                return;
            }

            var json = await FetchApiJson(rawIds);
            Log($"AfterGetDataAsync: replacing JsonDataSource ({json.Length} chars)");
            jsonDs.JsonSource = new CustomJsonSource(json);
            await jsonDs.FillAsync();
        }

        private static void Log(string message)
        {
            var line = $"[DXApp {DateTime.Now:HH:mm:ss.fff}] {message}";
            System.Diagnostics.Debug.WriteLine(line);
            try { System.IO.File.AppendAllText(@"C:\Temp\dxapp_debug.txt", line + "\n"); } catch { }
        }
    }
}
