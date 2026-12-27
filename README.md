# SimpleTranslation

SimplePlanes 2 聊天栏实时翻译插件（BepInEx 5 / HarmonyX）。监听多人聊天（飞行与设计师共用一套聊天栏），把消息发给外部翻译 API，按所选模式显示译文；翻译在后台线程完成，不阻塞游戏主线程。

---

## 1. 显示模式

| 模式 | 聊天栏显示 | 鼠标悬停 |
|---|---|---|
| `overwrite` | 只显示译文 | 原文 |
| `bilingual` | 原文 + 分隔符 + 译文（默认换行，两行对照） | 无 |
| `bubble` | 原文不变 | 译文 |

- **翻译失败**：红色小叉 + 错误信息拼进消息文本（位置随模式），按聊天栏实时宽度截断；左键重试，右键复制完整报错。
- **反向翻译状态**：EN 按钮叠蓝环（渐隐）/ 失败红环；自动模式指示为 EN 第二个字母右上角的 `#204AFF` 8px 圆点。
- **聊天行**：左键选中（半透明蓝高亮）、右键复制该行文本、Ctrl+C 复制选中行；点空白或滚出视口取消。失败行左键重试 / 右键复制错误。左键双击该行强制重新翻译（覆盖模式即双击译文，bilingual/bubble 双击原文）。
- **反向翻译键**走游戏原版绑定：**设置 → 按键 → Other → `SimpleTranslation: Translate Chat Input`**（默认 `F7`），没有物理兜底键。
- 安装 **GravyMenu** 后，游戏内多出 **「简单翻译」** 页（中文分组/名称），改动 1.5 秒自动写回 cfg。

---

## 2. 安装

1. 安装 **BepInEx 5.4.23.x（x64）**，确认 `<游戏目录>/BepInEx/core/BepInEx.dll` 存在。
2. 把 `build/SimpleTranslation.dll` 放到：

   ```text
   <游戏目录>/BepInEx/plugins/SimpleTranslation/SimpleTranslation.dll
   ```

3. **完全退出游戏**后覆盖；确认 `plugins` 下没有其他旧 `SimpleTranslation*.dll`。
4. 进游戏，打开 GravyMenu「简单翻译」页设置，或直接编辑 `BepInEx/config/com.sp2.simpletranslation.cfg`。

```powershell
Copy-Item .\build\SimpleTranslation.dll `
  "<Steam 库>\steamapps\common\SimplePlanes 2\BepInEx\plugins\SimpleTranslation\" -Force
```

---

## 3. 配置

cfg 路径：`<游戏目录>/BepInEx/config/com.sp2.simpletranslation.cfg`。

### 3.1 核心配置

| 配置 | 默认 | 说明 |
|---|---|---|
| `General/Enabled` | `true` | 总开关 |
| `General/Mode` | `overwrite` | `overwrite` / `bilingual` / `bubble` |
| `General/TargetLanguage` | `auto` | `auto`=跟随系统；也可 `zh-CN`、`zh-TW`、`en`、`ja` 等 |
| `General/BilingualSeparator` | `\n` | 双语分隔符；`\n` 换行、`\t` 制表 |
| `General/SourceLanguage` | `auto` | 源语言；`auto`=由接口检测（MyMemory 用本地探测） |
| `General/FontFallback` | `true` | 中文字体 fallback，见第 4 节 |
| `General/ExcludedLanguages` | `""` | 语言排除（逗号分隔，如 `en,ja`），见 3.3 |
| `Filter/FullBlacklist` | `""` | 整句黑名单（分号分隔正则），匹配则整条不翻译 |
| `Filter/FragmentBlacklist` | `@[A-Za-z0-9_]+;https?://[^\s]+;www\.[^\s]+` | 片段黑名单，匹配片段用 `[[n]]` 占位后还原 |
| `Translation/Provider` | `openai` | 翻译后端，见 3.2 |
| `Translation/Proxy` | `""` | HTTP 代理（如 `http://127.0.0.1:7890`）；留空=系统代理 |
| `Translation/BackendPicker` | `true` | GravyMenu 里后端用点击展开列表 |
| `Translation/RequestIntervalMs` | `150` | 每个并发请求线程两次请求之间的最小间隔 |
| `Translation/MaxConcurrency` | `4` | 同时进行的翻译请求数（1-8；免费接口限流时调低） |
| `Translation/TimeoutSeconds` | `12` | 单次超时 |
| `Translation/MaxRetries` | `2` | 失败重试次数 |
| `Translation/CacheSize` | `1000` | 原文→译文 LRU 条数 |
| `Translation/LogRequests` | `false` | 记录每次请求原文/译文（排错） |
| `Translation/ReverseTargetLanguage` | `en-US` | 反向翻译目标语言 |
| `Translation/ReverseMode` | `manual` | `manual`=按键/按钮翻译输入框；`auto`=发送前自动翻译 |
| `Translation/NewLineCombo`（按键组） | `Ctrl+Enter` | 换行键：`Ctrl+Enter`/`Shift+Enter`/`Alt+Enter`/`Ctrl+Shift+Enter`/`KeypadEnter` |
| `Translation/SwapNewLineAndSend`（按键组） | `false` | 交换换行/发送：开启后 Enter 换行、换行键发送 |
| `OtherTranslation/Enabled` | `true` | 聊天栏以外的翻译总开关 |
| `OtherTranslation/ServerDescription` | `true` | 服务器浏览器名称/简介翻译按钮 |
| `OtherTranslation/MultiplayerSettings` | `true` | 飞行中服务器设置页翻译按钮 |
| `OtherTranslation/CraftInstructions` | `true` | 载具说明翻译按钮 |

样式（GravyMenu「样式」）：

| 配置 | 默认 | 说明 |
|---|---|---|
| `Style/BubblePosition` | `Above` | 气泡相对聊天行的位置：`Above`/`Below`/`Left`/`Right` |
| `Style/BubbleFontSize` | `0` | 气泡字号；0=默认（tooltip 共享模板） |
| `Style/BubbleColor` | 空 | 气泡颜色 `#RRGGBB`/`#RRGGBBAA` |
| `Style/BilingualIndent` | `-1` | 双语译文缩进：-1=按名字长度，0=顶格 |
| `Style/NameWrapThreshold` | `0` | 玩家名超过该字符数时在 `>` 后强制换行 |
| `Style/ChatLeftAlign` | `false` | 原文/译文顶到聊天框左侧 |
| `Style/ResizeEnabled` | `true` | 允许拖动聊天框右下角改宽高、拖输入框底边改行数 |
| `Style/ChatWidth` / `ChatHeight` | `495` / `300` | 聊天框宽高（拖动后保存） |
| `Style/InputLines` | `1` | 输入框行数（拖动后保存） |
| `Style/HideInputGrip` | `false` | 隐藏输入框底部拖拽灰条 |

### 3.2 翻译后端

| Provider | 配置组 | 需要填 |
|---|---|---|
| `openai` | `[OpenAI]` | `BaseUrl`（兼容 `/chat/completions`）、`ApiKey`、`Model`、`SystemPrompt`（`{target}` 替换） |
| `google` | `[Google]` | `Endpoint`（默认免费端点，可换镜像；国内需代理） |
| `deepl` | `[DeepL]` | `ApiKey`、`UseFreeApi`、`Endpoint`（可空） |
| `baidu` | `[Baidu]` | `AppId`、`SecretKey`、`Endpoint` |
| `tencent` | `[Tencent]` | `SecretId`、`SecretKey`、`Region`、`ProjectId`、`Endpoint` |
| `indextranslate` | `[IndexTranslate]` | 默认免 key/免登录；`Endpoint`、`Model`、`UserAgent` |
| `mymemory` | `[MyMemory]` | 免 key；`Email`（填了额度更高）、`Endpoint` |
| `custom` | `[Custom]` | `Url`、`Method`、`Headers`、`Body`、`ResponsePath` |

OpenAI 兼容最小配置：

```toml
[Translation]
Provider = "openai"

[OpenAI]
BaseUrl = "https://api.deepseek.com/v1"
ApiKey = "sk-..."
Model = "deepseek-chat"
```

- Google 免费端点 `translate.googleapis.com` 大陆通常不可达；需代理/镜像或换后端。
- MyMemory 匿名额度较低，填 `Email`（作为 `de` 参数）提高额度；长文本按 480 字节分段。
- IndexTranslate 为 bilibili 免费公网接口，带固定 UA、关闭思考，高峰期可能限流。
- **性能**：`Translation/MaxConcurrency` 控制并发请求数（默认 4）；长文本会按后端单次上限自动切块并行翻译（OpenAI/IndexTranslate 800 字符、Google/Baidu 1200、Tencent 1500；MyMemory 仍由自身按 480 字节分段，DeepL/Custom 不切块）。聊天、选中服务器、设置页和载具说明走高优先级队列；服务器列表后台预取走低优先级队列，名称优先于简介，并有独立并发上限。出现 429/超频时把 `MaxConcurrency` 调低到 1-2。
- Custom：`Url` 支持 `{text}`/`{text_url}`/`{source}`/`{target}`；`Body` 支持 `{text}`/`{text_json}`/`{source}`/`{target}`；`ResponsePath` 为 JSON 路径，留空=响应即译文。

### 3.3 语言排除

`General/ExcludedLanguages` 填逗号分隔语言代码（如 `en,ja,ru`；`zh-CN`→`zh`）。这些语言的消息、服务器名称/简介、载具说明保持原文且不发起请求。支持：`en zh ja ko ru uk ar he th hi el vi fr de es pt it id tr pl nl sv da no fi cs hu ro`。由本地字符脚本 + 常见词启发式识别（无特征短句如 `gg` 按英语）。反向翻译不受影响。

### 3.4 过滤

1. `FullBlacklist`：任一分号分隔的正则匹配 → 整条不翻译；
2. 无 `\p{L}`（纯数字/符号/表情）→ 不翻译；
3. `FragmentBlacklist`：匹配片段替换为 `[[0]]`、`[[1]]`…（与 TMP 标签共用编号）；
4. 发送 API；
5. 还原占位符（兼容 `[[0]]`、`[ 0 ]`、`[0]`、`【0】`）。

正则无效只记警告并跳过；配置热更新。

### 3.5 反向翻译（输入框）

- **手动模式**：按 `F7`（原版动作）或 EN 按钮 → 翻译输入框并写回；写回后光标在译文末尾、显示从头部开始，移动光标后按光标滚动。
- **语言按钮**（输入框右侧、发送键左边）：点击打开语言下拉（en-US/zh-CN/zh-TW/ja/ko/ru/fr/de/es/pt/it/tr/ar/hi + 自定义）；顶部「反向翻译模式」+「自动/手动」互斥按钮；选择模式后或点面板外关闭；背景与聊天框同款。
- **自动模式**：点发送 / Enter 时先翻译，译文到达后自动发出并清空输入；翻译中按 `ESC` 只取消翻译（不触发游戏菜单）；失败红圈时不发送不清空；自动模式下 `F7` 无效。
- **长会话/场景切换**：每帧跟随实际聚焦的聊天输入框读写文本，自动把 EN 按钮/按键绑到新的聊天栏。
- **换行键**：`NewLineCombo`（默认 `Ctrl+Enter`）在聊天框聚焦时插一次换行并保持焦点，空行也能换；`SwapNewLineAndSend` 开启后 Enter 换行、换行键发送；中文输入法确认候选词不受影响。

### 3.6 其他翻译

- **服务器浏览器**：标题栏右端翻译按钮（图标 40px、环 62/10、灰/白、失败红环 + 浮窗）；开启后优先翻译当前选中服务器的名称和简介，已翻译完毕或未选中时再在后台并发预取所有服务器的名称（先）和简介；切换即显示；开关时所有行立即切换（每帧重写）；关闭回原文。右键双击按钮强制重新翻译当前选中的服务器名/简介。
- **飞行中服务器设置页**：`Server Name` 右侧按钮（相对标签右缘左移 27、下移 2），切换名称/简介译文；显示译文时不会把译文保存回 Steam Lobby；右键双击按钮强制重新翻译当前服务器名称和简介。
- **载具说明**：`Craft Instructions` 面板「自动打开」左侧 35×35 按钮（与关闭按钮等距），点译文↔原文即时切换；右键双击按钮强制重新翻译载具说明。
- 三个界面共用聊天栏的后端、缓存、超时与代理。

---

## 4. 中文字体

默认使用游戏字体；`General/FontFallback = true` 时检测中文 TMP fallback，找不到则用系统字体（微软雅黑/黑体/宋体/思源黑体/PingFang 等）创建动态 TMP 字体。已安装 `SP2Chinese` 时自动复用其 fallback。

---

## 5. 构建

```bash
./build.sh        # Linux/CI，离线，输出 build/SimpleTranslation.dll
./build.ps1       # Windows
```

- `.cs/.csproj/.ps1/.md` 需要 UTF-8 BOM；`build.sh` 注入 AssemblyVersion。
- 游戏 DLL 仅编译引用（不打包）；安装脚本把旧插件备份到 `BepInEx/SimpleTranslation-backups/`。

---

## 6. 许可证与第三方依赖

本项目使用 [PolyForm Noncommercial License 1.0.0](https://polyformproject.org/licenses/noncommercial/1.0.0)，
`Required Notice: Copyright (c) 2026 Spruce-Leaves`（见 `LICENSE`）。

允许个人/研究/教学/非营利使用与修改再分发（需保留许可证与 Required Notice）；禁止商业用途。

**运行时依赖（不随本插件分发，由用户环境/游戏提供；本插件只在编译时引用）**：

| 依赖 | 版本/来源 | 许可证 |
|---|---|---|
| BepInEx 5 | 5.4.23.x | **MIT**（标签 `v5.4.23.2`/`v5.4.23.5` 的 LICENSE，Copyright (c) 2018 Bepis）。仓库主干（master）当前 LICENSE 为 LGPL-2.1，具体以所用版本为准 |
| HarmonyX（`0Harmony`） | 2.9（BepInEx 自带） | MIT |
| Newtonsoft.Json | 游戏 `Managed` 自带 | MIT |
| UnityEngine / UGUI / TextMeshPro | 游戏自带 | Unity Companion License（专有，随游戏分发） |
| SimplePlanes 2 游戏程序集 | `Game.dll`/`Jundroo.Packages.dll`/`Jundroo.Common.dll` | Jundroo 专有，仅编译引用 |
| .NET/Mono 基础库 | 运行时 | MIT/BCL |

**可选依赖（可选安装的第三方插件，不随本插件分发；缺失时本插件仍可用）**：

- **GravyMenu**（`rygar.sp2.gravymenu`）：代码中以 `BepInDependency(..., SoftDependency)` 声明；
  只通过反射读取设置行/渲染配置页，不打包其 DLL；许可证以 GravyMenu 项目为准。
- **SP2Chinese**：仅检测其 TMP 中文字体 fallback，不引用其代码，也不声明插件依赖；
  许可证以其项目为准。

**其他**：

- 翻译后端（Google/DeepL/百度/腾讯/MyMemory/IndexTranslate/OpenAI 兼容）为外部 HTTP 服务，使用时受各自服务条款约束；本项目不包含其 SDK 或代码。
- 若将来打包分发 BepInEx 运行时（类似一键安装包），需按所打包版本附对应许可证：5.4.23.x 为 MIT 文本；若打包 LGPL-2.1 构建（如 UnityDoorstop 4.5）则附 LGPL 全文与源码获取方式。
