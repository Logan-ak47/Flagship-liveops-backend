// Drop into a Unity project. Uses UnityEngine.Networking and JsonUtility only.
using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

public sealed class FlagShipApiClient : MonoBehaviour
{
    [SerializeField] private string baseUrl = "http://localhost:8080";
    public string AccessToken { get; private set; }
    public string RefreshToken { get; private set; }

    public IEnumerator Login(string email, string password, Action<string> onError)
    {
        var body = JsonUtility.ToJson(new LoginRequest { email = email, password = password });
        using var request = Json("POST", "/api/auth/login", body);
        yield return request.SendWebRequest();
        if (request.result != UnityWebRequest.Result.Success) { onError(request.downloadHandler.text); yield break; }
        var tokens = JsonUtility.FromJson<TokenResponse>(request.downloadHandler.text);
        AccessToken = tokens.accessToken;
        RefreshToken = tokens.refreshToken;
    }

    public IEnumerator SubmitScore(long score, string mode, Action<string> onComplete)
    {
        var body = JsonUtility.ToJson(new ScoreRequest { score = score, mode = mode });
        using var request = Json("POST", "/api/scores", body);
        request.SetRequestHeader("Authorization", $"Bearer {AccessToken}");
        request.SetRequestHeader("Idempotency-Key", Guid.NewGuid().ToString("N"));
        yield return request.SendWebRequest();
        onComplete(request.downloadHandler.text);
    }

    public IEnumerator GetLeaderboard(string mode, string period, Action<string> onComplete)
    {
        using var request = UnityWebRequest.Get($"{baseUrl}/api/leaderboards/{mode}/{period}");
        yield return request.SendWebRequest();
        onComplete(request.downloadHandler.text);
    }

    public IEnumerator GetRemoteConfig(string key, Action<string> onComplete)
    {
        using var request = UnityWebRequest.Get($"{baseUrl}/api/config/{key}");
        yield return request.SendWebRequest();
        onComplete(request.downloadHandler.text);
    }

    private UnityWebRequest Json(string method, string path, string body)
    {
        var request = new UnityWebRequest(baseUrl + path, method);
        request.uploadHandler = new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(body));
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "application/json");
        return request;
    }

    [Serializable] private sealed class LoginRequest { public string email; public string password; }
    [Serializable] private sealed class ScoreRequest { public long score; public string mode; }
    [Serializable] private sealed class TokenResponse { public string accessToken; public string refreshToken; public string accessTokenExpiresAt; }
}
