using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ReviewLens.Web.Health;

namespace ReviewLens.Web.Reviews;

/// <summary>呼叫 ReviewLens.Api 的 HTTP client；錯誤一律轉成給使用者看的訊息，不丟出例外（使用者取消除外）。</summary>
public sealed class ReviewApiClient(HttpClient http)
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public Uri? BaseAddress => http.BaseAddress;

    /// <summary>送出多檔 Review，回傳 JSON 結果。</summary>
    public async Task<ApiResult<ReviewBatchResponse>> ReviewAsync(ReviewBatchRequest request, CancellationToken ct)
    {
        var result = await PostAsync("api/reviews/batch", request, ct);
        if (result.Response is not { } response)
        {
            return ApiResult<ReviewBatchResponse>.Fail(result.Errors);
        }

        using (response)
        {
            var batch = await response.Content.ReadFromJsonAsync<ReviewBatchResponse>(JsonOptions, ct);
            return batch is null
                ? ApiResult<ReviewBatchResponse>.Fail(["API 回傳的內容是空的。"])
                : ApiResult<ReviewBatchResponse>.Ok(batch);
        }
    }

    /// <summary>以相同的輸入取得 HTML 報告（API 會重新分析一次，因為程式碼不保存）。</summary>
    public async Task<ApiResult<string>> ReviewHtmlAsync(ReviewBatchRequest request, CancellationToken ct)
    {
        var result = await PostAsync("api/reviews/batch?format=html", request, ct);
        if (result.Response is not { } response)
        {
            return ApiResult<string>.Fail(result.Errors);
        }

        using (response)
        {
            return ApiResult<string>.Ok(await response.Content.ReadAsStringAsync(ct));
        }
    }

    /// <summary>取得 API 與相依服務的狀態；連不上 API 時回傳 null。</summary>
    public async Task<HealthResponse?> GetHealthAsync(CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));

            // 有相依服務異常時 API 回傳 503，內容仍是同樣格式。
            using var response = await http.GetAsync("health", timeout.Token);
            return await response.Content.ReadFromJsonAsync<HealthResponse>(JsonOptions, timeout.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return null;
        }
    }

    private async Task<(HttpResponseMessage? Response, IReadOnlyList<string> Errors)> PostAsync(string path, ReviewBatchRequest request, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.PostAsJsonAsync(path, request, JsonOptions, ct);
        }
        catch (HttpRequestException)
        {
            return (null, [$"無法連線到 ReviewLens API（{http.BaseAddress}）。請確認 API 已啟動。"]);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (null, [$"API 超過 {http.Timeout.TotalSeconds:N0} 秒沒有回應，已停止等待。檔案較多且開啟 AI 時，可以減少檔案數量，或調高 Api:TimeoutSeconds。"]);
        }

        if (response.IsSuccessStatusCode)
        {
            return (response, []);
        }

        using (response)
        {
            return (null, await ReadErrorsAsync(response, ct));
        }
    }

    /// <summary>把 API 的 ProblemDetails（400）轉成訊息；其他錯誤只顯示狀態碼。</summary>
    internal static async Task<IReadOnlyList<string>> ReadErrorsAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            try
            {
                var problem = await response.Content.ReadFromJsonAsync<ProblemDetailsResponse>(JsonOptions, ct);
                var errors = problem?.Errors?
                    .Where(e => !string.IsNullOrWhiteSpace(e.Reason))
                    .Select(e => string.IsNullOrWhiteSpace(e.Name) || e.Name == "generalErrors" ? e.Reason : $"{e.Name}：{e.Reason}")
                    .ToList();
                if (errors is { Count: > 0 })
                {
                    return errors;
                }
            }
            catch (JsonException)
            {
                // 不是 ProblemDetails，改用下面的一般訊息。
            }
        }

        return [$"API 回傳錯誤（HTTP {(int)response.StatusCode} {response.ReasonPhrase}）。"];
    }

    private sealed record ProblemDetailsResponse(int Status, string? Title, IReadOnlyList<ProblemErrorResponse>? Errors);

    private sealed record ProblemErrorResponse(string? Name, string Reason);
}

/// <summary>呼叫 API 的結果：成功時有 <see cref="Value"/>，失敗時有給使用者看的 <see cref="Errors"/>。</summary>
public sealed record ApiResult<T>(T? Value, IReadOnlyList<string> Errors)
{
    public bool Succeeded => Errors.Count == 0;

    public static ApiResult<T> Ok(T value) => new(value, []);

    public static ApiResult<T> Fail(IReadOnlyList<string> errors) => new(default, errors);
}
