using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization.Json;
using System.Text;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Auth
{
    internal static class DesktopAuthClient
    {
        private static readonly HttpClient SharedHttp;

        static DesktopAuthClient()
        {
#if !BIM_REVIT_ADDIN
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
#endif
            SharedHttp = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(25)
            };
        }

        internal static void EnsureSecurePortalUrl(string baseUrl)
        {
            if (!DesktopAuthSession.IsAllowedPortalUrl(baseUrl))
            {
                throw new InvalidOperationException(
                    "Desktop Sign-In requires an HTTPS portal URL (HTTP is only permitted for localhost).");
            }
        }

        public static string NormalizePortalBaseUrl(string rawUrl)
        {
            return CloudSyncBinding.NormalizeApiBaseUrl(rawUrl);
        }

        public static DesktopAuthStartResponse StartDeviceLogin(
            string portalBaseUrl,
            string hostApp,
            string machineName,
            string windowsUser)
        {
            var baseUrl = NormalizePortalBaseUrl(portalBaseUrl);
            EnsureSecurePortalUrl(baseUrl);
            var payload = new DesktopAuthStartRequest
            {
                HostApp = string.IsNullOrWhiteSpace(hostApp) ? "Navisworks" : hostApp.Trim(),
                MachineName = machineName ?? string.Empty,
                WindowsUser = windowsUser ?? string.Empty
            };

            return PostJson<DesktopAuthStartRequest, DesktopAuthStartResponse>(
                baseUrl + "/api/auth/desktop/start",
                payload);
        }

        public static DesktopAuthPollResponse PollDeviceLogin(string portalBaseUrl, string deviceCode)
        {
            var baseUrl = NormalizePortalBaseUrl(portalBaseUrl);
            EnsureSecurePortalUrl(baseUrl);
            var payload = new DesktopAuthPollRequest
            {
                DeviceCode = deviceCode ?? string.Empty
            };

            return PostJson<DesktopAuthPollRequest, DesktopAuthPollResponse>(
                baseUrl + "/api/auth/desktop/poll",
                payload);
        }

        public static DesktopAuthMeResponse RefreshProfile(string portalBaseUrl, string desktopToken)
        {
            var baseUrl = NormalizePortalBaseUrl(portalBaseUrl);
            EnsureSecurePortalUrl(baseUrl);
            using (var req = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/api/auth/desktop/me"))
            {
                if (!string.IsNullOrWhiteSpace(desktopToken))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", desktopToken.Trim());
                }

                using (var resp = SharedHttp.SendAsync(req).GetAwaiter().GetResult())
                {
                    var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    var dto = TryDeserialize<DesktopAuthMeResponse>(body) ?? new DesktopAuthMeResponse();
                    if (!resp.IsSuccessStatusCode)
                    {
                        dto.Ok = false;
                        if (string.IsNullOrWhiteSpace(dto.Error))
                        {
                            dto.Error = "HTTP " + (int)resp.StatusCode + " " + resp.ReasonPhrase;
                        }
                    }

                    return dto;
                }
            }
        }

        public static bool Logout(string portalBaseUrl, string desktopToken)
        {
            if (string.IsNullOrWhiteSpace(portalBaseUrl) || string.IsNullOrWhiteSpace(desktopToken))
            {
                return false;
            }

            try
            {
                var baseUrl = NormalizePortalBaseUrl(portalBaseUrl);
                EnsureSecurePortalUrl(baseUrl);
                using (var req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/api/auth/desktop/logout"))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", desktopToken.Trim());
                    req.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                    using (var resp = SharedHttp.SendAsync(req).GetAwaiter().GetResult())
                    {
                        return resp.IsSuccessStatusCode;
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        private static TResp PostJson<TReq, TResp>(string url, TReq payload)
            where TResp : class, new()
        {
            var json = Serialize(payload);
            using (var req = new HttpRequestMessage(HttpMethod.Post, url))
            {
                req.Content = new StringContent(json, Encoding.UTF8, "application/json");
                using (var resp = SharedHttp.SendAsync(req).GetAwaiter().GetResult())
                {
                    var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    var dto = TryDeserialize<TResp>(body) ?? new TResp();
                    if (!resp.IsSuccessStatusCode)
                    {
                        var errProp = typeof(TResp).GetProperty("Error");
                        var okProp = typeof(TResp).GetProperty("Ok");
                        okProp?.SetValue(dto, false);
                        var currentErr = errProp?.GetValue(dto) as string;
                        if (string.IsNullOrWhiteSpace(currentErr))
                        {
                            errProp?.SetValue(dto, "HTTP " + (int)resp.StatusCode + " " + resp.ReasonPhrase);
                        }
                    }

                    return dto;
                }
            }
        }

        private static string Serialize<T>(T value)
        {
            using (var ms = new MemoryStream())
            {
                var serializer = new DataContractJsonSerializer(typeof(T));
                serializer.WriteObject(ms, value);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private static T TryDeserialize<T>(string json) where T : class
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                {
                    var serializer = new DataContractJsonSerializer(typeof(T));
                    return serializer.ReadObject(ms) as T;
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
