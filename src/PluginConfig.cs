using System;
using System.Collections.Generic;
using BepInEx.Configuration;

namespace SimpleTranslation
{
    internal sealed class PluginConfig
    {
        public ConfigFile File { get; }

        public ConfigEntry<bool> Enabled { get; }
        public ConfigEntry<string> Mode { get; }
        public ConfigEntry<string> TargetLanguage { get; }
        public ConfigEntry<string> SourceLanguage { get; }
        public ConfigEntry<string> ExcludedLanguages { get; }
        public ConfigEntry<string> BilingualSeparator { get; }
        public ConfigEntry<bool> FontFallback { get; }

        public ConfigEntry<string> Provider { get; }
        public ConfigEntry<bool> BackendPicker { get; }
        public ConfigEntry<int> RequestIntervalMs { get; }
        public ConfigEntry<int> MaxConcurrency { get; }
        public ConfigEntry<int> TimeoutSeconds { get; }
        public ConfigEntry<int> MaxRetries { get; }
        public ConfigEntry<int> CacheSize { get; }
        public ConfigEntry<bool> LogRequests { get; }
        public ConfigEntry<string> Proxy { get; }
        public ConfigEntry<string> ReverseTargetLanguage { get; }
        public ConfigEntry<string> ReverseMode { get; }
        public ConfigEntry<string> NewLineCombo { get; }
        public ConfigEntry<bool> SwapNewLineAndSend { get; }

        public ConfigEntry<string> OpenAiBaseUrl { get; }
        public ConfigEntry<string> OpenAiApiKey { get; }
        public ConfigEntry<string> OpenAiModel { get; }
        public ConfigEntry<string> OpenAiSystemPrompt { get; }

        public ConfigEntry<string> GoogleEndpoint { get; }

        public ConfigEntry<string> DeepLApiKey { get; }
        public ConfigEntry<bool> DeepLFreeApi { get; }
        public ConfigEntry<string> DeepLEndpoint { get; }

        public ConfigEntry<string> BaiduAppId { get; }
        public ConfigEntry<string> BaiduSecretKey { get; }
        public ConfigEntry<string> BaiduEndpoint { get; }

        public ConfigEntry<string> TencentSecretId { get; }
        public ConfigEntry<string> TencentSecretKey { get; }
        public ConfigEntry<string> TencentRegion { get; }
        public ConfigEntry<int> TencentProjectId { get; }
        public ConfigEntry<string> TencentEndpoint { get; }

        public ConfigEntry<string> MyMemoryEndpoint { get; }
        public ConfigEntry<string> MyMemoryEmail { get; }

        public ConfigEntry<string> IndexTranslateEndpoint { get; }
        public ConfigEntry<string> IndexTranslateModel { get; }
        public ConfigEntry<string> IndexTranslateUserAgent { get; }

        public ConfigEntry<string> CustomUrl { get; }
        public ConfigEntry<string> CustomMethod { get; }
        public ConfigEntry<string> CustomHeaders { get; }
        public ConfigEntry<string> CustomBody { get; }
        public ConfigEntry<string> CustomResponsePath { get; }

        public ConfigEntry<string> BubblePosition { get; }
        public ConfigEntry<float> BubbleFontSize { get; }
        public ConfigEntry<string> BubbleColor { get; }
        public ConfigEntry<int> BilingualIndent { get; }
        public ConfigEntry<int> NameWrapThreshold { get; }
        public ConfigEntry<bool> ChatLeftAlign { get; }
        public ConfigEntry<bool> ResizeEnabled { get; }
        public ConfigEntry<float> ChatWidth { get; }
        public ConfigEntry<float> ChatHeight { get; }
        public ConfigEntry<int> InputLines { get; }
        public ConfigEntry<bool> HideInputGrip { get; }

        public ConfigEntry<bool> OtherTranslationEnabled { get; }
        public ConfigEntry<bool> ServerDescriptionTranslation { get; }
        public ConfigEntry<bool> MultiplayerSettingsTranslation { get; }
        public ConfigEntry<bool> CraftInstructionsTranslation { get; }

        public ConfigEntry<string> FilterFullBlacklist { get; }
        public ConfigEntry<string> FilterFragmentBlacklist { get; }

        public volatile bool ReloadRequested;

        public PluginConfig(ConfigFile config)
        {
            File = config;

            Enabled = config.Bind("General", "Enabled", true,
                Label("启用聊天翻译。关闭后聊天栏保持原样。", "常规", "启用聊天翻译"));

            Mode = config.Bind("General", "Mode", "overwrite",
                WithOptions(
                    "显示模式：overwrite=覆盖原句（悬停显示原文）；bilingual=双语对照；bubble=保留原文（悬停显示译文）。",
                    "常规", "显示模式",
                    new AcceptableValueList<string>("overwrite", "bilingual", "bubble")));

            TargetLanguage = config.Bind("General", "TargetLanguage", "auto",
                Label("目标语言。auto=跟随游戏/系统语言；也可填 zh-CN、zh-TW、en、ja 等。", "常规", "目标语言"));

            SourceLanguage = config.Bind("General", "SourceLanguage", "auto",
                Label("源语言。auto=由翻译接口自动检测。", "常规", "源语言"));

            ExcludedLanguages = config.Bind("General", "ExcludedLanguages", "",
                Label("语言排除（黑名单）：这些语言的原文不翻译，逗号分隔。支持 en/zh/ja/ko/ru/uk/ar/he/th/hi/el/vi/fr/de/es/pt/it/id/tr/pl/nl/sv/da/no/fi/cs/hu/ro；留空=不排除。示例：en,ja",
                    "常规", "排除语言"));

            BilingualSeparator = config.Bind("General", "BilingualSeparator", "\\n",
                Label("双语对照模式下原文与译文之间的分隔符。\\n 表示换行，\\t 表示制表符。", "常规", "双语分隔符"));

            FontFallback = config.Bind("General", "FontFallback", true,
                Label("当游戏字体不含中文时，自动用系统中文字体创建 TMP fallback。若已安装 SP2Chinese 等中文字体插件可保持开启（会自动跳过）。", "常规", "自动中文字体"));

            BackendPicker = config.Bind("Translation", "BackendPicker", true,
                Label("GravyMenu 里的翻译后端改为点击展开的列表；关闭后回到原版 Spinner 循环切换。",
                    "翻译接口", "后端下拉框"));

            Provider = config.Bind("Translation", "Provider", "openai",
                WithOptions(
                    "翻译后端：openai / google / deepl / baidu / tencent / mymemory / custom。"
                    + "mymemory 免密钥（匿名 5000/天，填 Contact Email 后 50000/天）。",
                    "翻译接口", "翻译后端",
                    new AcceptableValueList<string>(
                        "Google", "IndexTranslate", "MyMemory", "DeepL", "Baidu", "Tencent",
                        "OpenAI", "Custom")));

            RequestIntervalMs = config.Bind("Translation", "RequestIntervalMs", 150,
                Label("每个并发请求线程两次翻译请求之间的最小间隔（毫秒），用于避免触发接口限流。",
                    "翻译接口", "请求间隔（毫秒）"));

            MaxConcurrency = config.Bind("Translation", "MaxConcurrency", 4,
                WithRange(
                    "同时进行的翻译请求数（1=逐个请求；越大越快，免费接口出现 429/限流时调低到 1-2）。",
                    "翻译接口", "同时请求数", 1, 8));

            TimeoutSeconds = config.Bind("Translation", "TimeoutSeconds", 12,
                Label("单次翻译请求超时（秒）。", "翻译接口", "超时（秒）"));

            MaxRetries = config.Bind("Translation", "MaxRetries", 2,
                Label("翻译失败后的重试次数。", "翻译接口", "失败重试次数"));

            CacheSize = config.Bind("Translation", "CacheSize", 1000,
                Label("原文 -> 译文 的内存缓存条数上限（LRU）。", "翻译接口", "缓存条数"));

            LogRequests = config.Bind("Translation", "LogRequests", false,
                Label("记录每次翻译请求的原文/译文（仅排错用，日志会变大）。", "翻译接口", "记录翻译请求"));

            ReverseTargetLanguage = config.Bind("Translation", "ReverseTargetLanguage", "en-US",
                Label("反向翻译目标语言：输入框里按翻译键时，把文本翻译成该语言（如 en-US、zh-CN、ja）。",
                    "翻译接口", "反向翻译目标语言"));

            ReverseMode = config.Bind("Translation", "ReverseMode", "manual",
                WithOptions(
                    "反向翻译模式：manual=按翻译键/EN 按钮手动翻译输入框；auto=发送时先翻译再发出、发完清空输入（翻译中按 ESC 取消、失败不发送）。",
                    "翻译接口", "反向翻译模式",
                    new AcceptableValueList<string>("manual", "auto")));

            NewLineCombo = config.Bind("Translation", "NewLineCombo", "Ctrl+Enter",
                WithOptions(
                    "聊天输入框的换行键（插件直接检测，不走原版按键绑定；原版按键页不能绑定纯修饰键组合）。",
                    "按键", "换行键",
                    new AcceptableValueList<string>(
                        "Ctrl+Enter", "Shift+Enter", "Alt+Enter", "Ctrl+Shift+Enter", "KeypadEnter")));

            SwapNewLineAndSend = config.Bind("Translation", "SwapNewLineAndSend", false,
                Label("交换换行键与发送键：开启后 Enter 在输入框插入换行，换行键改为发送。",
                    "按键", "交换换行/发送键"));

            Proxy = config.Bind("Translation", "Proxy", "",
                Label("可选：HTTP 代理地址，例如 http://127.0.0.1:7890（Clash 默认端口）。留空=跟随系统代理；"
                    + "某些 Unity/Mono 环境读不到 Windows 系统代理，此时必须在这里显式填写。",
                    "翻译接口", "代理地址"));

            OpenAiBaseUrl = config.Bind("OpenAI", "BaseUrl", "https://api.openai.com/v1",
                Label("OpenAI 兼容接口的 base URL，例如 https://api.deepseek.com/v1 或自建服务。", "OpenAI 兼容", "接口地址"));

            OpenAiApiKey = config.Bind("OpenAI", "ApiKey", "",
                Label("OpenAI 兼容接口的 API Key（Bearer Token）。", "OpenAI 兼容", "API Key"));

            OpenAiModel = config.Bind("OpenAI", "Model", "gpt-4o-mini",
                Label("使用的模型名，例如 gpt-4o-mini、deepseek-chat。", "OpenAI 兼容", "模型"));

            OpenAiSystemPrompt = config.Bind("OpenAI", "SystemPrompt",
                "You are a translation engine. Translate the user message into {target}. Output only the translation, with no explanations, quotes or prefixes. Preserve line breaks and placeholders like [[0]] exactly.",
                Label("系统提示词。{target} 会替换成目标语言名称。", "OpenAI 兼容", "系统提示词"));

            GoogleEndpoint = config.Bind("Google", "Endpoint", "https://translate.googleapis.com/translate_a/single",
                Label("Google 翻译免费端点的 URL（可换成自建/镜像地址）。国内网络直连通常不可达。", "谷歌翻译", "接口地址"));

            DeepLApiKey = config.Bind("DeepL", "ApiKey", "",
                Label("DeepL API Key。", "DeepL", "API Key"));

            DeepLFreeApi = config.Bind("DeepL", "UseFreeApi", true,
                Label("true=使用 api-free.deepl.com（免费版），false=使用 api.deepl.com（专业版）。", "DeepL", "使用免费版"));

            DeepLEndpoint = config.Bind("DeepL", "Endpoint", "",
                Label("自定义 DeepL 端点；留空则按 UseFreeApi 自动选择。", "DeepL", "自定义地址"));

            BaiduAppId = config.Bind("Baidu", "AppId", "",
                Label("百度翻译开放平台的 APPID。", "百度翻译", "APPID"));

            BaiduSecretKey = config.Bind("Baidu", "SecretKey", "",
                Label("百度翻译开放平台的密钥。", "百度翻译", "密钥"));

            BaiduEndpoint = config.Bind("Baidu", "Endpoint", "https://fanyi-api.baidu.com/api/trans/vip/translate",
                Label("百度翻译接口地址。", "百度翻译", "接口地址"));

            TencentSecretId = config.Bind("Tencent", "SecretId", "",
                Label("腾讯云 API 密钥 SecretId。", "腾讯翻译", "SecretId"));

            TencentSecretKey = config.Bind("Tencent", "SecretKey", "",
                Label("腾讯云 API 密钥 SecretKey。", "腾讯翻译", "SecretKey"));

            TencentRegion = config.Bind("Tencent", "Region", "ap-guangzhou",
                Label("腾讯云区域，例如 ap-guangzhou。", "腾讯翻译", "区域"));

            TencentProjectId = config.Bind("Tencent", "ProjectId", 0,
                Label("腾讯云项目 ID，通常为 0。", "腾讯翻译", "项目 ID"));

            TencentEndpoint = config.Bind("Tencent", "Endpoint", "https://tmt.tencentcloudapi.com",
                Label("腾讯机器翻译接口地址。", "腾讯翻译", "接口地址"));

            MyMemoryEndpoint = config.Bind("MyMemory", "Endpoint",
                "https://api.mymemory.translated.net/get",
                Label("MyMemory 公共接口地址（无需 API Key）。", "MyMemory", "接口地址"));

            MyMemoryEmail = config.Bind("MyMemory", "Email", "",
                Label("可选联系邮箱，作为 de 参数提交：免费额度从 5000 提到 50000。留空=匿名调用。",
                    "MyMemory", "联系邮箱"));

            // Bind order decides the GravyMenu section order, so this group sits
            // directly below MyMemory.
            IndexTranslateEndpoint = config.Bind("IndexTranslate", "Endpoint",
                "https://index-translate.bilibili.com/v1/chat/completions",
                Label("IndexTranslate 免费公网接口（OpenAI 兼容 chat/completions，无需 Key/登录）。",
                    "IndexTranslate", "接口地址"));

            IndexTranslateModel = config.Bind("IndexTranslate", "Model", "Index-Translate-35B-A3B",
                Label("模型名，默认 Index-Translate-35B-A3B。", "IndexTranslate", "模型"));

            IndexTranslateUserAgent = config.Bind("IndexTranslate", "UserAgent",
                "Index-Translate-Client/1.0",
                Label("请求 User-Agent。服务在 WAF 后面，官方客户端 UA 是 Index-Translate-Client/1.0。",
                    "IndexTranslate", "User-Agent"));

            CustomUrl = config.Bind("Custom", "Url", "",
                Label("自定义接口 URL。支持占位符 {text}、{text_url}、{source}、{target}。", "自定义接口", "接口 URL"));

            CustomMethod = config.Bind("Custom", "Method", "POST",
                Label("自定义接口 HTTP 方法：GET 或 POST。", "自定义接口", "请求方法"));

            CustomHeaders = config.Bind("Custom", "Headers", "",
                Label("自定义请求头，每行一个，格式 Key: Value。例如：Authorization: Bearer xxx", "自定义接口", "请求头"));

            CustomBody = config.Bind("Custom", "Body", "",
                Label("POST 请求体模板。支持占位符 {text}、{text_json}、{source}、{target}。", "自定义接口", "请求体模板"));

            CustomResponsePath = config.Bind("Custom", "ResponsePath", "",
                Label("从响应 JSON 中取译文的路径，例如 data.translations.0.text；留空表示响应体本身就是译文。", "自定义接口", "响应取值路径"));

            BubblePosition = config.Bind("Style", "BubblePosition", "Above",
                WithOptions("气泡（tooltip）出现在聊天行的哪一侧。", "样式", "气泡位置",
                    new AcceptableValueList<string>("Above", "Below", "Left", "Right")));

            BubbleFontSize = config.Bind("Style", "BubbleFontSize", 0f,
                Label("气泡文字字号；0=使用游戏默认。注意 tooltip 使用共享模板，修改会影响所有原生气泡。", "样式", "气泡字号"));

            BubbleColor = config.Bind("Style", "BubbleColor", "",
                Label("气泡文字颜色（#RRGGBB 或 #RRGGBBAA）；留空=游戏默认。同样影响所有原生气泡。", "样式", "气泡颜色"));

            BilingualIndent = config.Bind("Style", "BilingualIndent", -1,
                Label("双语模式下译文缩进的空格数；-1=按玩家名长度自动，0=顶格。", "样式", "双语缩进"));

            NameWrapThreshold = config.Bind("Style", "NameWrapThreshold", 0,
                Label("玩家名超过该字符数时，在 > 之后强制换行；0=不换行。", "样式", "名字换行阈值"));

            ChatLeftAlign = config.Bind("Style", "ChatLeftAlign", false,
                Label("开启后原文/译文换行顶到聊天框左侧（不缩进）。", "样式", "消息顶格"));

            ResizeEnabled = config.Bind("Style", "ResizeEnabled", true,
                Label("允许拖动聊天框右下角改变宽高和输入框宽度。", "样式", "允许拖拽缩放"));

            ChatWidth = config.Bind("Style", "ChatWidth", 495f,
                Label("聊天框宽度（拖动右下角后自动保存）。", "样式", "聊天框宽度"));

            ChatHeight = config.Bind("Style", "ChatHeight", 300f,
                Label("聊天框高度（拖动右下角后自动保存）。", "样式", "聊天框高度"));

            InputLines = config.Bind("Style", "InputLines", 1,
                Label("输入框显示行数（拖动聊天框与输入框之间的间隙后自动保存）；>1 时自动换行。",
                    "样式", "输入框行数"));

            HideInputGrip = config.Bind("Style", "HideInputGrip", false,
                Label("隐藏输入框底部的拖拽灰条（只隐藏外观，仍然可以拖动）。", "样式", "隐藏输入框拖拽条"));

            // Keep the bind order: GravyMenu lists sections in this order, so
            // "其他翻译" appears after "样式" (the styles section).
            OtherTranslationEnabled = config.Bind("OtherTranslation", "Enabled", true,
                Label("聊天栏以外的界面翻译（目前是服务器浏览器的服务器简介）总开关。",
                    "其他翻译", "启用其他翻译"));

            ServerDescriptionTranslation = config.Bind("OtherTranslation", "ServerDescription", true,
                Label("在服务器浏览器的「服务器简介」标题旁显示翻译按钮；点一下切换原文/译文。",
                    "其他翻译", "服务器简介翻译按钮"));

            MultiplayerSettingsTranslation = config.Bind("OtherTranslation", "MultiplayerSettings", true,
                Label("飞行中「服务器设置」页：在服务器名称后显示翻译按钮，切换服务器名称/简介的译文。",
                    "其他翻译", "服务器设置页翻译"));

            CraftInstructionsTranslation = config.Bind("OtherTranslation", "CraftInstructions", true,
                Label("飞行中载具说明（Craft Instructions）面板：在「自动打开」勾选按钮左侧显示翻译按钮。",
                    "其他翻译", "载具说明翻译"));

            // "过滤" section: text is filtered before it is sent to a provider.
            FilterFullBlacklist = config.Bind("Filter", "FullBlacklist", "",
                Label("整句黑名单：分号分隔的 C# 正则；任一匹配则整条消息不翻译（留空=不启用）。例：^!.*;^\\[系统\\]",
                    "过滤", "整句黑名单"));

            FilterFragmentBlacklist = config.Bind("Filter", "FragmentBlacklist",
                "@[A-Za-z0-9_]+;https?://[^\\s]+;www\\.[^\\s]+",
                Label("片段黑名单：分号分隔的正则；匹配到的片段（如 @玩家名、网址）不翻译，用 [[n]] 占位后原样还原。",
                    "过滤", "片段黑名单"));

            AttachReloadHandlers();

            // Keep the stored value in the same mixed case the dropdown uses,
            // so the native spinner shows "Google"/"IndexTranslate" instead of
            // an old lowercase key. ResolveProviderId() lower-cases it again.
            var normalized = BackendMenu.DisplayName(ResolveProviderId());
            if (!string.Equals(Provider.Value, normalized, StringComparison.Ordinal))
            {
                Provider.Value = normalized;
            }
        }

        /// <summary>True when auto mode sends the translated draft automatically.</summary>
        private HotkeyCombo _newLineCombo;
        private string _newLineComboSource;

        /// <summary>Parsed NewLineCombo; rebuilt only when the setting text changes.</summary>
        public HotkeyCombo ResolveNewLineCombo()
        {
            var source = NewLineCombo.Value ?? string.Empty;
            if (_newLineCombo != null &&
                string.Equals(source, _newLineComboSource, StringComparison.Ordinal))
            {
                return _newLineCombo;
            }

            _newLineCombo = HotkeyCombo.Parse(source);
            _newLineComboSource = source;
            return _newLineCombo;
        }

        public bool ResolveReverseAuto()
        {
            return string.Equals(
                (ReverseMode.Value ?? "manual").Trim(),
                "auto",
                StringComparison.OrdinalIgnoreCase);
        }

        public ChatTranslationMode ResolveMode()
        {
            var value = (Mode.Value ?? string.Empty).Trim().ToLowerInvariant();
            switch (value)
            {
                case "bilingual":
                case "bilingual_contrast":
                    return ChatTranslationMode.Bilingual;
                case "bubble":
                    return ChatTranslationMode.Bubble;
                default:
                    return ChatTranslationMode.Overwrite;
            }
        }

        public string ResolveProviderId()
        {
            var value = (Provider.Value ?? string.Empty).Trim().ToLowerInvariant();
            return value.Length == 0 ? "openai" : value;
        }

        public string ResolveSeparator()
        {
            var value = BilingualSeparator.Value ?? "\\n";
            return value.Replace("\\n", "\n").Replace("\\t", "\t");
        }

        /// <summary>
        /// GravyMenu shows ConfigEntry keys by default, but its "gravy:label" tag
        /// overrides the visible name and "gravy:section" overrides the group.
        /// Keep config keys ASCII so the .cfg stays stable, localize via tags.
        /// </summary>
        private static ConfigDescription Label(string description, string section, string label)
        {
            return new ConfigDescription(
                description,
                null,
                "gravy:section=" + section,
                "gravy:label=" + label);
        }

        private static ConfigDescription WithOptions(
            string description, string section, string label, AcceptableValueBase acceptable)
        {
            return new ConfigDescription(
                description,
                acceptable,
                "gravy:section=" + section,
                "gravy:label=" + label);
        }

        private static ConfigDescription WithRange(
            string description, string section, string label, int min, int max)
        {
            return new ConfigDescription(
                description,
                new AcceptableValueRange<int>(min, max),
                "gravy:section=" + section,
                "gravy:label=" + label);
        }

        private HashSet<string> _excludedCache;

        /// <summary>
        /// Parsed ExcludedLanguages as normalized ISO-639-1 codes ("zh-CN" and
        /// "zh-TW" both become "zh"). Cached until the setting changes because
        /// the chat path calls this for every visible row.
        /// </summary>
        public HashSet<string> ResolveExcludedLanguages()
        {
            var cached = _excludedCache;
            if (cached != null)
            {
                return cached;
            }

            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var value = (ExcludedLanguages.Value ?? string.Empty).ToLowerInvariant();
            var parts = value.Split(
                new[] { ',', ';', '|', ' ', '\t', '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < parts.Length; i++)
            {
                var key = parts[i].Trim();
                var dash = key.IndexOf('-');
                if (dash > 0)
                {
                    key = key.Substring(0, dash);
                }

                if (key.Length > 0)
                {
                    set.Add(key);
                }
            }

            _excludedCache = set;
            return set;
        }

        private void AttachReloadHandlers()
        {
            Provider.SettingChanged += OnReloadSettingChanged;
            OpenAiBaseUrl.SettingChanged += OnReloadSettingChanged;
            OpenAiApiKey.SettingChanged += OnReloadSettingChanged;
            OpenAiModel.SettingChanged += OnReloadSettingChanged;
            OpenAiSystemPrompt.SettingChanged += OnReloadSettingChanged;
            GoogleEndpoint.SettingChanged += OnReloadSettingChanged;
            DeepLApiKey.SettingChanged += OnReloadSettingChanged;
            DeepLFreeApi.SettingChanged += OnReloadSettingChanged;
            DeepLEndpoint.SettingChanged += OnReloadSettingChanged;
            BaiduAppId.SettingChanged += OnReloadSettingChanged;
            BaiduSecretKey.SettingChanged += OnReloadSettingChanged;
            BaiduEndpoint.SettingChanged += OnReloadSettingChanged;
            TencentSecretId.SettingChanged += OnReloadSettingChanged;
            TencentSecretKey.SettingChanged += OnReloadSettingChanged;
            TencentRegion.SettingChanged += OnReloadSettingChanged;
            TencentProjectId.SettingChanged += OnReloadSettingChanged;
            TencentEndpoint.SettingChanged += OnReloadSettingChanged;
            CustomUrl.SettingChanged += OnReloadSettingChanged;
            CustomMethod.SettingChanged += OnReloadSettingChanged;
            CustomHeaders.SettingChanged += OnReloadSettingChanged;
            CustomBody.SettingChanged += OnReloadSettingChanged;
            CustomResponsePath.SettingChanged += OnReloadSettingChanged;
            MyMemoryEndpoint.SettingChanged += OnReloadSettingChanged;
            MyMemoryEmail.SettingChanged += OnReloadSettingChanged;
            IndexTranslateEndpoint.SettingChanged += OnReloadSettingChanged;
            IndexTranslateModel.SettingChanged += OnReloadSettingChanged;
            IndexTranslateUserAgent.SettingChanged += OnReloadSettingChanged;
            Proxy.SettingChanged += OnReloadSettingChanged;
            ExcludedLanguages.SettingChanged += OnExcludedLanguagesChanged;
            FilterFullBlacklist.SettingChanged += OnFilterChanged;
            FilterFragmentBlacklist.SettingChanged += OnFilterChanged;
        }

        private void OnFilterChanged(object sender, EventArgs e)
        {
            TextFilter.Invalidate();
        }

        private void OnExcludedLanguagesChanged(object sender, EventArgs e)
        {
            _excludedCache = null;
        }

        private void OnReloadSettingChanged(object sender, EventArgs e)
        {
            ReloadRequested = true;
        }
    }
}
