using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace STranslate.Plugin.Tts.Dictionary;

public sealed partial class Main : ITtsPlugin
{
    private const string BrowseOrigin = "https://www.dictionary.com/browse/";
    private const string AudioOrigin = "https://audio.dictionary.com/";
    private const int MaxCacheEntries = 128;

    private readonly ConcurrentDictionary<string, byte[]> _audioCache = new(StringComparer.OrdinalIgnoreCase);
    private IPluginContext Context { get; set; } = null!;
    private Settings Settings { get; set; } = null!;
    private Control? _settingUi;

    public void Init(IPluginContext context)
    {
        Context = context;
        Settings = context.LoadSettingStorage<Settings>();
    }

    public Control GetSettingUI()
    {
        return _settingUi ??= new UserControl
        {
            Content = new TextBlock
            {
                Text = Context.GetTranslation("STranslate_Plugin_Tts_Dictionary_Notice"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(16)
            }
        };
    }

    public async Task PlayAudioAsync(string text, CancellationToken cancellationToken = default)
    {
        var word = NormalizeWord(text);
        if (_audioCache.TryGetValue(word, out var cachedAudio))
        {
            await Context.AudioPlayer.PlayAsync(cachedAudio, cancellationToken);
            return;
        }

        var options = CreateRequestOptions(BrowseOrigin);
        var pageUrl = BrowseOrigin + Uri.EscapeDataString(word);
        var html = await Context.HttpService.GetAsync(pageUrl, options, cancellationToken);
        var match = AudioPathRegex().Match(html);
        if (!match.Success)
            throw new InvalidOperationException($"Dictionary.com 没有找到 {word} 的发音。");

        var audioPath = WebUtility.HtmlDecode(match.Groups["path"].Value).TrimStart('/');
        var audioUrl = AudioOrigin + audioPath;
        var audio = await Context.HttpService.GetAsBytesAsync(
            audioUrl,
            CreateRequestOptions(pageUrl),
            cancellationToken);

        if (audio.Length == 0)
            throw new InvalidOperationException($"Dictionary.com 返回了空的发音文件：{word}");

        if (_audioCache.Count >= MaxCacheEntries)
            _audioCache.Clear();
        _audioCache[word] = audio;

        await Context.AudioPlayer.PlayAsync(audio, cancellationToken);
    }

    public void Dispose()
    {
        _audioCache.Clear();
        _settingUi = null;
    }

    private static string NormalizeWord(string text)
    {
        var word = text.Trim().ToLowerInvariant();
        if (!EnglishWordRegex().IsMatch(word))
            throw new InvalidOperationException("Dictionary 发音仅支持单个英文单词。");
        return word;
    }

    private static Options CreateRequestOptions(string referer) => new()
    {
        Headers = new Dictionary<string, string>
        {
            ["User-Agent"] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/136.0 Safari/537.36",
            ["Accept-Language"] = "en-US,en;q=0.9",
            ["Referer"] = referer
        },
        Timeout = TimeSpan.FromSeconds(12)
    };

    [GeneratedRegex("^[a-z]+(?:['-][a-z]+)*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EnglishWordRegex();

    [GeneratedRegex("data-audiosrc\\s*=\\s*[\\\"'](?<path>[^\\\"']+\\.mp3)[\\\"']", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AudioPathRegex();
}
