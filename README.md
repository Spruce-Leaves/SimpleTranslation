# SimpleTranslation

SimplePlanes 2 聊天栏实时翻译插件（BepInEx 5 / Harmony）。

监听游戏内多人聊天（飞行场景与设计师共用同一套聊天栏），把每条消息送去外部翻译 API，
再按所选模式把译文显示回聊天栏。翻译在后台线程完成，不阻塞游戏主线程。

---

## 1. 三种显示模式

| 模式 | 聊天栏显示 | 鼠标悬停 |
|---|---|---|
| `overwrite` | 只显示译文（覆盖原句） | 显示原消息 |
| `bilingual` | 原文 + 分隔符 + 译文（默认换行，两行对照） | 无 |
| `bubble` | 保持原文 | 显示译文 |

翻译失败时红色小叉和错误信息会作为消息文本的一部分显示，位置跟随显示模式：双语对照在译文行
（与译文同缩进）、覆写模式在 `名字> ` 之后、气泡模式在译文气泡里；字号、行高与普通消息一致。
错误按聊天栏实时宽度截断（拖动聊天框后重新截断），左键重试，右键把完整报错复制到剪贴板。
反向翻译时 EN 语言按钮上会出现一个透明度从 100% 渐隐到 10% 的蓝色圆环，失败变成一圈
红环，再按一次翻译键即可重试。

反向翻译键走游戏原版按键绑定：**设置 → 按键 → Other → `SimpleTranslation: Translate
Chat Input`**（默认 `F7`）。0.6.2 起没有物理兜底键，按键页里改的键就是唯一生效的键。

装好 **GravyMenu** 后，`GravyMenu` 面板里会多出一个 **「简单翻译」** 页，所有设置项
（含中文显示名和中文分组）都可以在游戏内直接改；改动 1.5 秒后自动写回
`BepInEx/config/com.sp2.simpletranslation.cfg`，不需要手动保存。

---

## 2. 安装

1. 给 SimplePlanes 2 安装 **BepInEx 5.4.23.2（x64）**，确认
   `<游戏目录>/BepInEx/core/BepInEx.dll` 存在。
2. 把 `build/SimpleTranslation.dll` 放到：

   ```text
   <游戏目录>/BepInEx/plugins/SimpleTranslation/SimpleTranslation.dll
   ```

3. **完全退出游戏**后再覆盖 DLL。BepInEx 会递归加载 `plugins` 下的 DLL，
   请确认没有在别的子目录里留下旧的 `SimpleTranslation*.dll`。
4. 启动游戏，进入有聊天栏的场景，打开 GravyMenu 的 **「简单翻译」** 页设置，或直接编辑
   `BepInEx/config/com.sp2.simpletranslation.cfg`。

也可以用 PowerShell 直接复制（路径按实际 Steam 库调整）：

```powershell
Copy-Item .\build\SimpleTranslation.dll `
  "<Steam 库>\steamapps\common\SimplePlanes 2\BepInEx\plugins\SimpleTranslation\" -Force
```

---

## 3. 配置

首次启动游戏后会生成：

```text
<游戏目录>/BepInEx/config/com.sp2.simpletranslation.cfg
```

最关键的几项：

| 配置 | 默认 | 说明 |
|---|---|---|
| `General/Enabled` | `true` | 总开关 |
| `General/Mode` | `overwrite` | `overwrite` / `bilingual` / `bubble` |
| `General/TargetLanguage` | `auto` | `auto` = 跟随游戏/系统语言；也可写 `zh-CN`、`zh-TW`、`en`、`ja` 等 |
| `General/BilingualSeparator` | `\n` | 双语模式的分隔符；`\n` 为换行，`\t` 为制表符 |
| `General/ExcludedLanguages` | `""` | 语言排除黑名单（逗号分隔语言代码，如 `en,ja`）；这些语言的原文不翻译 |
| `Filter/FullBlacklist` | `""` | 整句黑名单：分号分隔的正则，任一匹配则整条消息不翻译 |
| `Filter/FragmentBlacklist` | `@[A-Za-z0-9_]+;https?://[^\s]+;www\.[^\s]+` | 片段黑名单：匹配到的片段（@名/网址）不翻译，用 `[[n]]` 占位后还原 |
| `Translation/Provider` | `openai` | `openai` / `google` / `deepl` / `baidu` / `tencent` / `mymemory` / `custom` |
| `Translation/BackendPicker` | `true` | GravyMenu 里翻译后端是否用点击展开的列表；`false`=原版 Spinner 循环 |
| `Translation/Proxy` | `""` | 可选 HTTP 代理，如 `http://127.0.0.1:7890`；留空=跟随系统代理 |
| `Translation/RequestIntervalMs` | `150` | 两条请求之间的最小间隔，避免限流 |
| `Translation/TimeoutSeconds` | `12` | 单次请求超时 |
| `Translation/MaxRetries` | `2` | 失败重试次数 |
| `Translation/CacheSize` | `1000` | 原文→译文的 LRU 缓存条数 |
| `Translation/ReverseTargetLanguage` | `en-US` | 反向翻译目标语言（输入框按 `F7`/自定义键） |
| `Translation/ReverseMode` | `manual` | 反向翻译模式：`manual`=按键/按钮翻译输入框；`auto`=发送时先翻译再发出 |
| `按键/NewLineCombo`（GravyMenu「按键」组） | `Ctrl+Enter` | 聊天输入框换行键（下拉：Ctrl+Enter / Shift+Enter / Alt+Enter / Ctrl+Shift+Enter / KeypadEnter） |
| `按键/SwapNewLineAndSend`（GravyMenu「按键」组） | `false` | 交换换行/发送：开启后 `Enter` 换行、换行组合键发送 |
| `Translation/Provider` | `openai` | 翻译后端；国内网络建议 `indextranslate`/`baidu`/`tencent`/`mymemory` 或 OpenAI 兼容（DeepSeek） |

> **语言排除**：把不想翻译的语言代码填进 `General/ExcludedLanguages`（逗号分隔，
> 如 `en,ja,ru`），这些语言的消息、服务器名称/简介、载具说明都会保持原文，也不会再发起
> 翻译请求。支持 `en`、`zh`、`ja`、`ko`、`ru`、`uk`、`ar`、`he`、`th`、`hi`、`el`、`vi`、
> `fr`、`de`、`es`、`pt`、`it`、`id`、`tr`、`pl`、`nl`、`sv`、`da`、`no`、`fi`、`cs`、
> `hu`、`ro`；写 `zh-CN`/`en-US` 也可以（只取主语言）。语言由本地字符脚本 + 常见词
> 启发式识别，不需要联网；没有特征字符的短句（如 `gg`、`ok`）按英语处理。
>
> **选择翻译后端**：GravyMenu 的「翻译接口 → 翻译后端」是一行可点击的文本（显示当前后端），
> 点击后在下方展开八种后端的列表（当前项高亮、不透明黑底、无标题）；顺序是
> Google → IndexTranslate → MyMemory（三个免密钥免登录）→ DeepL → 百度 → 腾讯 →
> OpenAI → 自定义。按钮/行文字用 `Google`、`IndexTranslate`、
> `MyMemory`、`DeepL` 这类大小写混合的名字。改完立即生效，不需要重启。
>
> **Google 端点提示**：`translate.googleapis.com` 在中国大陆通常不可达，日志里会表现为
> `request timed out` / `A task was canceled`。需要代理/镜像，或者改用百度、腾讯、
> OpenAI 兼容接口。
>
> **关于代理**：Unity 的 Mono 运行时不保证读取 Windows 的 WinINet 系统代理，
> 所以浏览器能上 Google 不代表插件能上。请在 GravyMenu「简单翻译 → 翻译接口 → 代理地址」
> 中显式填写本地 HTTP 代理，例如 Clash 默认 `http://127.0.0.1:7890`、
> V2Ray 常见 `http://127.0.0.1:10809`。留空表示跟随系统代理；填写后新请求会立即走代理
> （配置 1.5 秒自动保存，provider 会自动重建）。

### 3.1 OpenAI 兼容接口（默认）

适用于 OpenAI、DeepSeek、任何兼容 `/chat/completions` 的服务：

```toml
[Translation]
Provider = "openai"

[OpenAI]
BaseUrl = "https://api.deepseek.com/v1"
ApiKey = "sk-..."
Model = "deepseek-chat"
```

`SystemPrompt` 里的 `{target}` 会被替换成目标语言名称（例如 `Simplified Chinese`）。

### 3.2 Google 翻译免费端点

零配置、无需 Key，但需要能访问 `translate.googleapis.com`，且可能被限流。
可把 `Google/Endpoint` 换成自建或镜像地址。

### 3.3 DeepL

```toml
[Translation]
Provider = "deepl"

[DeepL]
ApiKey = "xxxxxxxx-xxxx-xxxx-xxxx:fx"
UseFreeApi = true
```

### 3.4 百度翻译

```toml
[Translation]
Provider = "baidu"

[Baidu]
AppId = "..."
SecretKey = "..."
```

### 3.5 腾讯云机器翻译

```toml
[Translation]
Provider = "tencent"

[Tencent]
SecretId = "..."
SecretKey = "..."
Region = "ap-guangzhou"
ProjectId = 0
```

### 3.6 IndexTranslate（免密钥免登录）

```toml
[Translation]
Provider = "IndexTranslate"

[IndexTranslate]
Endpoint = "https://index-translate.bilibili.com/v1/chat/completions"
Model = "Index-Translate-35B-A3B"
UserAgent = "Index-Translate-Client/1.0"
```

- 使用 bilibili Index-Translate 的官方免费公网 API（`https://index-translate.bilibili.com/v1`），
  OpenAI 兼容、**无需 API Key、无需登录**，默认模型 `Index-Translate-35B-A3B`。
- 插件会带官方客户端 UA `Index-Translate-Client/1.0`（服务在 WAF 后面），并在请求里关闭
  思考（`enable_thinking=false`）；目标语言用中文名写进中文指令。
- 配置组 `[IndexTranslate]` 在 GravyMenu 里排在 MyMemory 下面；`Endpoint`/`Model`/
  `UserAgent` 都可改。
- 免费接口有社区共享的限流，高峰期可能超时或返回非 JSON；失败会显示为聊天行里的
  `× IndexTranslate …`，可左键重试或换后端。

### 3.7 MyMemory（免密钥）

```toml
[Translation]
Provider = "mymemory"

[MyMemory]
Email = ""
Endpoint = "https://api.mymemory.translated.net/get"
```

- 公共接口不需要 API Key；匿名每天 5000（字符/词，以官方为准），填 `Email` 后作为 `de`
  参数提交，额度提到 50000。
- 单次请求的 `q` 最多 **500 UTF-8 字节**（中文约 166 字），插件按 480 字节切分，
  优先在空白/标点处断开，并把译文按原分隔符拼回。
- HTTP 200 不代表成功：插件会校验 `responseStatus` 与 `quotaFinished`，把
  `INVALID LANGUAGE PAIR`、`QUERY LENGTH LIMIT EXCEEDED`、额度用尽等转成可读错误。
- `General/SourceLanguage` 为 `auto` 时，MyMemory 不支持自动检测，插件用本地脚本探测
  （中/日/韩/俄/拉丁）来补源语言；检测结果与目标语言相同时直接返回原文，不消耗额度。
- `ja-JP` 这类带地区的代码会被折成主语言码（中文保留 `zh-CN`/`zh-TW` 区分）。

### 3.8 样式（GravyMenu → 简单翻译 → 样式）

| 配置 | 默认 | 说明 |
|---|---|---|
| `Style/BubblePosition` | `Above` | 气泡相对聊天行的位置：`Above` / `Below` / `Left` / `Right` |
| `Style/BubbleFontSize` | `0` | 气泡文字字号；`0`=游戏默认。tooltip 是共享模板，改动会影响所有原生气泡 |
| `Style/BubbleColor` | 空 | 气泡文字颜色（`#RRGGBB`/`#RRGGBBAA`）；同样影响所有原生气泡 |
| `Style/BilingualIndent` | `-1` | 双语译文缩进：`-1`=按玩家名长度自动，`0`=顶格 |
| `Style/NameWrapThreshold` | `0` | 玩家名超过该字符数时，在 `>` 之后强制换行；`0`=不换行 |
| `Style/ChatLeftAlign` | `false` | 原文/译文换行是否顶到聊天框左侧（关闭=按名字宽度缩进） |
| `Style/ResizeEnabled` | `true` | 允许拖动聊天框右下角改变宽高和输入框宽度 |
| `Style/ChatWidth` | `495` | 聊天框宽度；拖动右下角后自动保存 |
| `Style/ChatHeight` | `300` | 聊天框高度；拖动右下角后自动保存 |
| `Style/InputLines` | `1` | 输入框显示行数（拖动输入框底部灰条后自动保存），>1 时自动换行 |
| `Style/HideInputGrip` | `false` | 隐藏输入框底部的拖拽灰条（仅隐藏外观，仍可拖动） |

说明：

- **双语对齐**：译文行按 `玩家名> ` 的字符宽度缩进，与原文开头对齐；名字过长（超过阈值）时在 `>` 后换行。
- **悬挂缩进**：按 `TextMeshPro.GetPreferredValues` 实测的像素宽度插入空格并逐字符换行，自动回绕的行也会缩进到 `名字> ` 之后；`ChatLeftAlign` 可改为顶格。
- **原文过长时**：如果原文本身在 `名字> ` 之后就换行了，译文自动改为顶格（不再悬挂缩进），避免双重缩进。
- **聊天框缩放**：聊天框右下角有一个半透明把手，拖动改宽高，输入面板宽度随之变化；松手后尺寸写入配置，重启保留。

### 3.9 反向翻译

在聊天输入框里输入文本后，按 **翻译键**（默认 `F7`，也是原版按键动作
`SimpleTranslation_TranslateInput`，可在 设置 → 按键 → Other 里改键），插件会把输入框
文本翻译成 `Translation/ReverseTargetLanguage`（默认 `en-US`）并写回输入框，发送前可再确认。

输入框右侧、发送键左边有一个圆形语言按钮：

- 点击打开语言下拉，常用语言（en-US / zh-CN / zh-TW / ja / ko / ru / fr / de / es / pt /
  it / tr / ar / hi）点一下即切换；
- 最后一项支持自定义语言代码（如 `en-US`、`zh-CN`），写入
  `Translation/ReverseTargetLanguage` 并即时生效。

> **长会话/场景切换**：进出飞行、切换服务器后聊天栏会重建。插件会跟随你实际聚焦的
> 聊天输入框（每帧记录 `EventSystem` 选区）读/写文本，并自动把 EN 按钮和按键绑到新的
> 聊天栏，不需要重开游戏或重进服务器。

**自动模式**（语言下拉框顶部「反向翻译模式」→ `自动`，或 `Translation/ReverseMode = "auto"`）：

- 点发送时先翻译输入框内容，译文到达后自动发出并清空输入；
- 翻译中（EN 按钮转蓝圈）按 `ESC` 可以打断：不发送、不清空输入，迟到的结果会被丢弃；
- 翻译失败（红圈）时**不发送、不清空**输入，方便修改后重发；
- 自动模式下反向翻译的绑定键（`F7` / 自定义键）不生效，避免手动重复翻译；
- 模式按钮与手动模式互斥，切换后 `●` 标记跟随；面板顶端位置不变，下方语言列表向下让位；
- 自动模式时 EN 按钮第二个字母的右上角有一个 `#204AFF` 的 8px 圆点，切回手动消失。
- **回车发送也生效**：按钮和 `Enter` 都走同一个发送守卫，自动模式下两者都会先翻译；
- **换行键**：GravyMenu「按键」组的「换行键」（下拉 `Ctrl+Enter` / `Shift+Enter` /
  `Alt+Enter` / `Ctrl+Shift+Enter` / `KeypadEnter`）由插件直接检测（原版按键页不能绑定纯修饰键
  组合），聊天框聚焦时插入换行并保持焦点，空行也能插入；同组的「交换换行/发送键」开启后
  `Enter` 换行、组合键发送；
- 语言下拉框背景与聊天框同款（半透明深色 + 20 单位圆角），不再是直角黑框。

### 3.10 自定义 HTTP 接口

```toml
[Translation]
Provider = "custom"

[Custom]
Url = "https://example.com/translate?q={text_url}&to={target}"
Method = "POST"
Headers = "Authorization: Bearer xxx"
Body = "{\"text\":{text_json},\"target\":\"{target}\"}"
ResponsePath = "data.translations.0.text"
```

- `Url` 支持 `{text}`、`{text_url}`（URL 编码）、`{source}`、`{target}`。
- `Body` 支持 `{text}`、`{text_json}`（JSON 转义）、`{source}`、`{target}`。
- `ResponsePath` 是 `JToken.SelectToken` 路径；留空表示响应体本身就是译文。

### 3.11 其他翻译（服务器简介/名称/设置页）

服务器浏览器（多人菜单 → 服务器列表）右侧的「服务器简介」面板里，标题栏右端会多出一个
半透明的方形按钮（图标为亮灰色翻译标志）：

- 按钮图标直径 40px，翻译中外面套一圈渐变加载环（直径 62px、线宽不变，与反向翻译按钮同款），
  完成即消失；失败显示同尺寸红环，并在按钮下方浮窗显示错误信息；
- 不翻译时图标为灰色，翻译开启后变白；
- 开启后会在后台**自动翻译列表中所有服务器的名称和简介**（名称优先），不需要逐个切换
  服务器；切换时直接显示已缓存的译文，只有尚未译好的当前服务器才显示加载环；
- 再点一下 → 两处都还原原文；
- 翻译请求复用聊天栏的后端、缓存、超时与代理设置；失败时按钮短暂变红，再点一次重试；
- 简介/名称/面板未打开或配置关闭时按钮自动隐藏；
- 切换服务器后，若翻译仍处于开启状态，会自动翻译新服务器的名称和简介；
- 开启/关闭翻译后面板内**所有**服务器行立即切换到译文/原文，不需要点刷新列表
  （列表每帧重绘，插件每帧重写行文本）。

飞行中打开「服务器设置」页（多人游戏内的设置）时，`Server Name` 文字右侧也会出现同样的
翻译按钮：一次切换**服务器名称**和**服务器简介输入框**的译文；显示译文时点击描述输入框
再点别处，不会把译文保存成服务器简介。

配置（GravyMenu → 简单翻译 → **其他翻译**）：

| 配置 | 默认 | 说明 |
|---|---|---|
| `OtherTranslation/Enabled` | `true` | 聊天栏以外的界面翻译总开关 |
| `OtherTranslation/ServerDescription` | `true` | 服务器浏览器的简介/名称翻译按钮 |
| `OtherTranslation/MultiplayerSettings` | `true` | 飞行中「服务器设置」页的名称/简介翻译按钮 |

反向翻译相关：按键动作在 设置→按键→Other 的 `SimpleTranslation: Translate Chat Input`；
0.6.2 起没有物理兜底键。

### 3.12 载具说明翻译

飞行中打开带有说明的载具时，`Craft Instructions` 面板标题栏的「自动打开」勾选按钮左侧会
出现一个 35×35 的翻译按钮（与勾选按钮同大、与「关闭」按钮等距，图标/加载环样式同
服务器浏览器）：

- 点击后把载具说明翻译成 `General/TargetLanguage` 并替换显示，再点立即还原（不用关面板）；
- 翻译中显示加载环，失败显示红环并在按钮下方浮窗显示错误；
- 不翻译时图标灰色，开启后变白；关闭/重开面板、换载具后状态保持；
- 配置：`OtherTranslation/CraftInstructions`（默认 `true`）。

### 3.13 过滤（整句 / 片段黑名单）

GravyMenu → 简单翻译 → **过滤**：

| 配置 | 默认 | 说明 |
|---|---|---|
| `Filter/FullBlacklist` | `""` | 整句黑名单：分号分隔的 C# 正则，任一匹配则**整条消息不翻译** |
| `Filter/FragmentBlacklist` | `@[A-Za-z0-9_]+;https?://[^\s]+;www\.[^\s]+` | 片段黑名单：分号分隔的正则，匹配到的片段（@玩家名、网址）**不翻译**，用 `[[n]]` 占位后原样还原 |

处理顺序（短路）：

1. **整句黑名单**：任一正则匹配 → 直接跳过，不请求 API；
2. **基础拦截**：文本没有任何语言字符（`\p{L}` 不匹配：纯数字 / 符号 / 表情）→ 跳过；
3. **片段黑名单**：匹配片段替换为 `[[0]]`、`[[1]]`…（与 TMP 富文本标签共用编号）；
4. 把处理后的安全文本发给翻译 API；
5. **还原**：译文里的占位符还原成原始片段，兼容 `[[0]]`、`[ 0 ]`、`[0]`、`【0】` 等
   后端改动过的写法。

```toml
[Filter]
FullBlacklist = "^!;^\\[系统\\]"
FragmentBlacklist = "@[A-Za-z0-9_]+;https?://[^\\s]+;www\\.[^\\s]+"
```

- 正则无效时只记警告并跳过该条，不会中断翻译；
- `;` 是分隔符（换行也可以），正则本身需要分号时可写 `\u003B`；
- 整句黑名单/基础拦截命中时聊天行保持原文，也不会使用旧缓存译文（改配置后新消息立即生效）；
- 片段黑名单对反向翻译（输入框）同样生效，@名/网址不会被翻掉。

---

## 4. 中文字体

聊天译文由游戏自己的 TMP 文本组件显示。如果游戏默认字体没有中文字形：

1. 已安装 `SP2Chinese` 等中文字体插件时，插件会检测到可用的中文 fallback 并直接复用。
2. 否则 `General/FontFallback = true` 时，插件会尝试从系统字体
   （微软雅黑 / 黑体 / 宋体 / 思源黑体 / PingFang 等）创建 TMP fallback。
3. 如果系统没有任何中文字体，译文可能显示为方块。此时可安装 SP2Chinese，
   或在 config 中关闭 `FontFallback` 后自行提供字体资源。

---

## 5. 工作原理（便于排错）

- 通过 Harmony patch `MultiplayerChatScript.OnChatMessageReceived` 捕获新消息；
- 后台线程调用翻译 API，结果经 `ConcurrentQueue` 回到主线程；
- patch `MultiplayerChatScript.FormatMessageRichText`，在游戏格式化消息正文前替换为译文；
- patch `CreateMessageWidget`，记录每条消息对应的行 Widget，译文晚到时写回该行；
- 气泡/覆盖模式的 tooltip 设置在该行的 Juicy `Widget.Tooltip` 上；
- TMP 富文本标签（如 `<link>`）在送入翻译 API 前会被替换为占位符，返回后还原。

日志前缀统一为 `SimpleTranslation:`，可在 `BepInEx/LogOutput.log` 中搜索。

---

## 6. 已知限制

- 只翻译通过游戏聊天栏显示的消息（`MultiplayerChatScript`）；大厅/主菜单若有独立聊天
  实现，需要另外适配。
- 自己发送的消息是否出现取决于服务器是否回传；不回传则不翻译。
- 翻译是异步的：覆盖/双语模式会先短暂显示原文，译文到达后替换。
- 极少数翻译服务会破坏占位符，导致 `<link>` 等富文本标签丢失（不影响文字本身）。
- 多人游戏中只影响本地显示，不会修改发送出去的消息。

---

## 7. 构建

```bash
# Linux / CI：用 Roslyn csc 直接编译，不依赖 NuGet
./build.sh

# Windows：需要 .NET SDK
.\build.ps1
```

输出：`build/SimpleTranslation.dll`。

游戏程序集只作为编译引用（`Private=false`），不会被打进发布包。

---

## 8. 验证清单

以下为发布前的实机检查项（需要 Windows 游戏实例）：

1. 完全退出游戏，安装 DLL，启动后 `BepInEx/LogOutput.log` 出现：

   ```text
   SimpleTranslation 0.7.0 loaded.
   SimpleTranslation: patched Assets.Scripts.Flight.UI.MultiplayerChatScript::FormatMessageRichText
   SimpleTranslation: patched Assets.Scripts.Flight.UI.MultiplayerChatScript::CreateMessageWidget
   SimpleTranslation: patched Assets.Scripts.Flight.UI.MultiplayerChatScript::OnChatMessageReceived
   SimpleTranslation: Harmony hooks installed (6 methods).
   ```
   （其余 patch 行省略。）

2. 打开 GravyMenu 的「简单翻译」页，填入 API Key 并保存（没有 F8 设置窗口了）。
3. 打开 设置 → 按键 → Other，确认有 `SimpleTranslation: Open/Close Settings` 条目，
   并能改成其他键盘键；改键后新键立即生效。
4. 打开 GravyMenu 面板，确认多出 **「简单翻译」** 页，且设置项显示中文名和中文分组。
5. 把 `Translation/Provider` 设为实际可用的后端并填入 Key；日志里应出现
   `SimpleTranslation: [原文] => [译文]`（`LogRequests=true` 时）或不再报
   `translate failed`。
6. 在聊天栏发一条英文消息（或让其他玩家发），确认：
   - `overwrite`：原句被译文替换，悬停显示原句；
   - `bilingual`：原文与译文同时显示，分隔符正确；
   - `bubble`：原句不变，悬停显示译文。
7. 切换模式、目标语言，确认已有消息行即时刷新。
8. 中文译文没有显示为方块；若显示方块，检查日志里的字体 fallback 记录。
9. 检查其他模组/零件属性输入框不受影响（本插件只调整聊天栏自身的布局，不修改全局样式表）。
10. 重新进入场景/换局后，新消息仍能翻译，旧行不会重复翻译。
11. `BepInEx/plugins` 下没有重复的 `SimpleTranslation*.dll`。
12. 在 `ExcludedLanguages` 里填 `en` 后重启/重连：英文消息保持原文、日志里没有对应
    `[原文] => [译文]`；中文/日文消息仍照常翻译。清空后恢复。
13. 过滤：`FullBlacklist=^!` 时 `!xxx` 整条不翻译；纯数字/符号消息不翻译；默认片段黑名单下
    `hi @bob https://x.com` 的译文里 `@bob` 和 URL 原样保留（`LogRequests=true` 时 API
    输入是 `hi [[0]] [[1]]`）。
14. 反向自动模式：语言菜单顶部「反向翻译模式」+「自动/手动」，`●` 互斥切换；自动模式下
    点发送/按 Enter 都先转蓝圈、译文到达后自动发出并清空；翻译中 ESC 取消（输入保留）；
    失败红圈时不发送不清空；自动模式 F7 无反应，切回手动恢复。
15. Enter 发送：默认 `SwapNewLineAndSend=false`、`NewLineCombo=Ctrl+Enter` 时 Enter 直接发送
    （自动模式下先翻译）；0.6.5 在 `TMP_InputField.OnUpdateSelected` 前接管 Enter，不再改
    `lineType`，不会全选。
16. 换行：`Ctrl+Enter` 只插一次换行、不选中整行、焦点保持、空行也能插；中文输入法候选词
    确认不受影响；`SwapNewLineAndSend=true` 后 Enter 换行。GravyMenu 的「按键」组里有换行键/
    交换两项。输入框占位文字在 1→多行拖动时 Y 不变；自动模式 EN 第二个字母右上角有 #204AFF 圆点。
17. ESC：自动翻译中按 ESC 只取消翻译，不打开/关闭游戏侧边菜单。
18. 语言下拉：点「自动/手动」能切换并关闭；点面板外关闭（射线命中判断，点面板内任何按钮
    都不会被误关）；按键页只剩 `Translate Chat Input`。
13. 打开服务器浏览器并选中一个带简介的服务器：标题 `Server Description` 右侧应出现亮灰色
    方形翻译按钮；点一下简介变成译文，再点一下还原原文；切换服务器时按钮跟随标题且不遮挡
    其它控件；`OtherTranslation/ServerDescription=false` 时不显示按钮。

如果 patch 未生效，日志会输出 `SimpleTranslation: Harmony patch failed:` 加完整堆栈，
请在 issue 中附上该段日志。

---

## 9. 许可证

本项目使用 [PolyForm Noncommercial License 1.0.0](https://polyformproject.org/licenses/noncommercial/1.0.0)，
`Required Notice: Copyright (c) 2026 Spruce-Leaves`（见 `LICENSE`）。

- 允许：个人使用、研究、教学、非营利机构使用，以及修改和再分发（需保留许可证文本与 Required Notice）。
- 禁止：任何商业用途（包括收费整合包、收费服务器、以盈利为目的的产品）；商业授权需单独联系作者。

第三方依赖遵循各自许可证：BepInEx 5（LGPL-2.1）、HarmonyX（MIT）。
