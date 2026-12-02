using System.Text.Json;
using System.Text.Json.Serialization;
using Unfold.Core;

namespace Unfold.Desktop;

public sealed record AccountScreenCopy
{
    public required string WindowTitle { get; init; }
    public required string LoginStep { get; init; }
    public required string WelcomeTitle { get; init; }
    public required string GoogleButton { get; init; }
    public required string QuitButton { get; init; }
    public required string CancelButton { get; init; }
    public required string RetryButton { get; init; }
    public required string SigningInButton { get; init; }
    public required string BrowserWaiting { get; init; }
    public required string BrowserReturn { get; init; }
    public required string SignInFailed { get; init; }
    public required string SignInCancelled { get; init; }
    public required string SignInUnavailable { get; init; }
    public required string SignedInLabel { get; init; }
    public required string AccountSection { get; init; }
    public string SignOutButton { get; init; } = L.Key("로그아웃");
    public string SignedOutLabel { get; init; } = L.Key("로그인되지 않음");
    public string SignOutUnavailable { get; init; } = L.Key("앱에서 로그아웃했어요. 서버 세션 종료는 확인하지 못했어요.");
    public string RestoreUnavailable { get; init; } = L.Key("로그인 정보를 확인하지 못했어요. 다시 시도해 주세요.");
    public string SessionStorageUnavailable { get; init; } = L.Key("로그인 정보를 안전하게 저장하거나 삭제하지 못했어요. OS 보안 저장소 접근을 확인해 주세요.");
    public required string Copyright { get; init; }

    /// <summary>The same copy in the current app language. Text without a translation stays as configured.</summary>
    public AccountScreenCopy Localized()
    {
        var copy = this with { };
        foreach (var property in typeof(AccountScreenCopy).GetProperties())
            if (property.PropertyType == typeof(string)) property.SetValue(copy, L.T((string)property.GetValue(this)!));
        return copy;
    }
}

public sealed record AccountScreenContent(int SchemaVersion, string Brand, string CompanionText, string CompanionImage,
    AccountScreenCopy Copy)
{
    public AccountScreenContent Localized() => this with { Copy = Copy.Localized() };
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
        { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };
    public static string AssetRoot => Path.Combine(AppContext.BaseDirectory, "Assets", "Account");
    public static AccountScreenContent Load(string? path = null)
    {
        path ??= Path.Combine(AssetRoot, "entry-screen.json");
        try { return Parse(File.ReadAllText(path)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            // A presentation edit must not prevent the local app from starting.
            using var stream = typeof(AccountScreenContent).Assembly.GetManifestResourceStream("Unfold.Account.entry-screen.json")!;
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd());
        }
    }
    internal static AccountScreenContent Parse(string json)
    {
        var content = JsonSerializer.Deserialize<AccountScreenContent>(json, JsonOptions);
        if (content is null || content.SchemaVersion != 1 || string.IsNullOrWhiteSpace(content.Brand) || content.CompanionText is null
            || string.IsNullOrWhiteSpace(content.CompanionImage) || Path.GetFileName(content.CompanionImage) != content.CompanionImage
            || content.CompanionImage.Contains('\\') || content.Copy is null
            || typeof(AccountScreenCopy).GetProperties().Any(p => string.IsNullOrWhiteSpace((string?)p.GetValue(content.Copy))))
            throw new InvalidDataException("Invalid account presentation configuration.");
        return content;
    }
}
