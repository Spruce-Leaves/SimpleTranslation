# SimpleTranslation 交接文档

> 插件：SimplePlanes 2 聊天栏实时翻译（BepInEx 5 / Harmony）。
> 最新：版本 **0.7.0**，构建 `cc06e2bb`（257,024 字节）。
> HANDOFF 最后修订：2026-12（0.7.0：自动模式指示改回圆点 #204AFF，8px，位置 +3,+3）。
> 先读仓库根目录的 `SP2_BepInEx5_Plugin_Development_Guide.md`；本文只记本插件结论。

---

## 0.5 版本规则（必须遵守）

版本号 `主.次.修订`，每段一位数字：`0.0.9 → 0.1.0 → …`。每改一次递增末段，并：

1. 同步 `src/Plugin.cs` 的 `PluginVersion` 与 `SimpleTranslation.csproj` 的 `<Version>`；
2. `./build.sh`，确认 `build/SimpleTranslation.dll` 更新；
3. `git commit`（一句话）；
4. 更新本文的版本/构建记录/SHA256；
5. 发布时生成 `dist/SimpleTranslation-X.Y.Z.zip`（`dist/` 已 gitignore）；
6. 提交前 `.githooks/pre-commit` 扫描新增行密钥（`git config core.hooksPath .githooks`；
   人工确认的误报写 `.githooks/secret-allow.txt`；急用 `SKIP_SECRET_CHECK=1`）。

---

## 1. 环境与目录

| 项 | 值 |
|---|---|
| 游戏 | SimplePlanes 2（Windows x64），Unity 6000.3.20f1 |
| 加载器 | BepInEx 5.4.23.2（HarmonyX 2.9），进程 `SimplePlanes 2.exe` |
| 编译引用 | `<开发副本>/SimplePlanes 2/SimplePlanes 2_Data/Managed` |
| 实机安装 | `<Steam>/steamapps/common/SimplePlanes 2/BepInEx/plugins/SimpleTranslation/` |
| 实机日志 | `BepInEx/LogOutput.log`（硬链接到 `SimpleTranslation/LogOutput.log`，直接读这份） |

> 装错目录（装进开发副本）不会生效；日志出现 `Loading [SimpleTranslation]` 才算装上。

```text
SimpleTranslation/
├─ SimpleTranslation.csproj / build.sh / build.ps1 / install.ps1
├─ README.md / HANDOFF.md / LICENSE / .githooks/ / res/Translation.png
└─ src/
   ├─ Plugin.cs / PluginConfig.cs
   ├─ Game/ ChatPatches, ChatDisplay, ChatReflection, ChatRowRegistry, ChatLayout,
   │        ChatPanelResize, ChatInputResize, ChatUi, ChatStatusOverlay, LanguageMenu,
   │        BackendMenu, GravyBackendPatch, NativeInputActions, FontSupport,
   │        ServerDescriptionTranslation, MultiplayerSettingsTranslation,
   │        CraftInstructionsTranslation, TranslationIcon, TranslationRing, AutoSend
   └─ Translation/ 缓存、服务、RichTextProtector、TextFilter、LanguageDetector、
                   HotkeyCombo、Providers/（8 个后端）
```

构建产物：`build/SimpleTranslation.dll`（游戏 DLL 只引用、不打包）。

---

## 2. 已验证的游戏 API

### 2.1 聊天（Game.dll）

- `MultiplayerChatScript.FormatMessageRichText(name,message)`（private，唯一格式化入口，
  返回 `{Name}> {Message}`）、`CreateMessageWidget(ChatMessage)`、`OnChatMessageReceived`、
  `OnWidgetInitialized`、`SetOpen(bool)`。
- `ChatMessage`/`ChatMessageEventArgs` 是 **internal** → `ChatReflection` 反射；短名查找，
  Game.dll 优先。
- XML：输入面板 `chat-open-visible`（MiddleLeft，450×RowHeight）；消息面板
  `chat-open-visible`（TopLeft，495×300，position 10 -65）；`chat-input` 是 stretch；
  消息行是单个左对齐 Text；系统消息 `PlayerName=null`，走 `ServerMessageFormat`。

### 2.2 Juicy Widget（Jundroo.Packages.dll）

- `Widget.Height/Width` 是 `Nullable<float>` 布局字段；`SetStyle` 写实例样式；样式刷新会重应用
  anchor/height/width/position/rect 属性 → 改 RectTransform 前必须
  `ChatLayout.DetachRectStyle`，之后每帧写。
- `Widget._widgets`（private）子控件；`FindWidget/FindWidgetsByClass`、`Tooltip`、`Rect`、
  `HasClass`、`IsSelected`。
- `TextWidget.Text` getter 返回 TMP.text，setter 也写 TMP；`TextWidget.RichText` 是游戏写入的
  原始文本（独立字段 `_richText`，我们的 Text 写入不影响）——**判断“原文变化”用它**。
- `InputWidget`：`Text`、`Input`（TMP_InputField，含 ChildLayout/textViewport/lineType/
  verticalScrollbar）、`Padding`（setter 写 ChildLayout inset）。
- `ListControl<T>`（WidgetControl）：`Items`（List<T>）、`SelectedItem`、`CreateListItem`
  （`Action<Widget,ListItem<T>>`，**第二参数是池包装**）、`UpdateView`（**不会**重跑已存在行的
  CreateListItem）、`_selectedItems`；选中行 class 是 `list-item-selected`。
- `CraftInstructionsScript`（Flight.UI.Panels）：`_instructionsText`（TextWidget）、
  `_showOnStart`（Widget，35×35）。
- `MultiplayerSettingsPanelScript`：`_serverNameTextWidget`（TextWidget）、
  `_serverDescriptionWidget`（InputWidget）。
- `ServerBrowserDialogScript`：`_descriptionText`（TextWidget）、`_listControl`；
  `UpdateSelectedStatus()` 用 `RichText` 写 “Game Version + Settings + Description”。

### 2.3 GravyMenu（可选依赖，全反射访问）

- `ConfigTab.AddEntry` 不再 patch；`GravyPanelScript.Rebuild()`；面板根 pivot 是 (0,1)，
  XML `position` 表示左上角。
- Provider 行靠每秒轮询扫描；`AccessTools.TypeByName` 首次约 12s，禁用（改用 `FindType`）。

### 2.4 原版按键（Rewired）

- patch `Rewired.InputManager_Base.Awake` Prefix 注入 `SimpleTranslation_TranslateInput`
  （id 92001），patch `GameInputs.IsActionInMapCategory` 放行 `Other`；默认 F7，无物理兜底
  （0.6.2 移除 `ReverseHotkey`/`UI/Hotkey` 与 F8 设置窗）。
- 换行组合键不走 Rewired：`Translation/NewLineCombo`（默认 `Ctrl+Enter`）由 `HotkeyCombo`
  直接读 Unity 输入，因为原版按键页不能绑定纯修饰键组合。

---

## 3. 当前实现

- **聊天捕获/显示**：`OnChatMessageReceived` Postfix → `ChatRowRegistry.Enqueue`；
  `FormatMessageRichText` Prefix 换正文；`CreateMessageWidget` Postfix 记行，译文到达
  `BuildLayoutRichText` 回写。模式 overwrite/bilingual/bubble。
- **翻译服务**：后台线程 + ConcurrentQueue + LRU(1000) + 重试/超时；**缓存精确 key**
  （0.3.9 删掉前缀匹配，否则短消息会借用长消息译文）。
- **失败提示**：写进行 RichText（双语在译文行、覆写在名字后、气泡在 tooltip），字号/行高/缩进
  与消息一致，按行宽截断；左键按行命中重试（精确匹配，30s 兜底），右键复制。
- **反向翻译**：输入框 → `SimpleTranslation_TranslateInput`（默认 F7）→
  `ReverseTargetLanguage`（默认 en-US）→ 写回；EN 按钮叠渐隐蓝环，失败红环；语言面板原生
  Juicy（两列 + 顶部模式行，程序化 TMP 标签）。
- **反向失效兜底**：聊天栏场景重建后 `ChatUi.EnsureAlive()` 重装；语言面板位置 clamp。
- **输入框布局**：`DetachRectStyle` 删样式 rect/padding，`ApplyPanel` 每帧写；消息框高 =
  `ChatHeight - (InputLines-1)*LineHeight`；`chat-input` stretch 每帧归零；行高 = 48+(n-1)*26.88。
- **输入框视觉**：程序化 256×256/radius80（4x 超采样 + 1px 羽化）圆角，`ppuMult=4` 固定 20 单位；
  发送键程序化正圆 + `type=Simple`；EN/发送键固定 TopRight 40×40；缩放手柄 30px 锚
  `chat-background` 右下并用背景 sprite Mask 裁剪。
- **配置**：GravyMenu「简单翻译」页，全部项带 `gravy:section/label`；后端下拉由
  `GravyBackendPatch` 轮询 Provider 行（精确 label / 自身 rect / 跳过未激活）打开
  `BackendMenu`；选完写 `Provider.Value = DisplayName(id)` + `Rebuild()`。
- **服务器浏览器简介**：`_descriptionText` 正文；按钮在 dialog 根、标题栏右端；`SyncText` 用
  `TextWidget.RichText` 判断原文/切换；`UpdateSelectedStatus` Postfix 恢复译文；迟到结果按
  RichText 丢弃。
- **服务器名称 + 预翻译**：翻译开启后用 `ListControl.Items` 预翻译全部服务器的 Name 和完整
  简介文本（名称优先、0.08s/个入队；简介按 `UpdateSelectedStatus` 格式重建）；
  `CreateListItem` 包装对新行写译名；**`RepaintNames()` 直接遍历 `ListControl.Rect` 下 TMP
  按缓存写译名**（`UpdateView` 不会重跑已存在行，必须直写）；关闭时 `RestoreAllNames()` 回原文。
- **指示圈/图标**：`TranslationRing`（反向同款渐变环）；只对当前选中服务器的请求显示环；
  服务器 62px/10px、设置页 42px/6px、载具 50px/10px；图标 40/20/28，白纹理 + `Image.color`
  灰（不翻译 0.55）/白（翻译 1.0）/红（失败）；失败红环 + Canvas 根错误浮窗。
- **服务器设置页（飞行中）**：`_serverNameTextWidget`/`_serverDescriptionWidget`，按钮在
  `Server Name` label 右缘 +6 - 27（左移 27）、下移 2；`UpdateFromSteamLobbyData` Postfix 恢复译文；
  `OnServerDescriptionChanged` Prefix 在显示译文时跳过保存（防把译文写成服务器简介）。
- **载具说明**：`CraftInstructionsScript._instructionsText`；按钮在
  `show-on-startup-button` 左侧（35×35、图标 28、环 50/10）；说明被游戏重写时 `SyncText`
  恢复；状态独立。
- **字体**：检测中文 TMP fallback，否则系统字体建动态 `TMP_FontAsset`。

---

## 4. 构建与安装

```bash
./build.sh                 # Linux/CI，离线
.\build.ps1                # Windows
.\install.ps1 -GameRoot "<Steam>/steamapps/common/SimplePlanes 2"
```

- `.cs/.csproj/.ps1/.md` 需要 UTF-8 BOM（`build.sh` 不带）；`build.sh` 注入 AssemblyVersion。
- 安装脚本把旧插件备份到 `BepInEx/SimpleTranslation-backups/`（不能放 plugins 内）。
- `build.sh` 把 `res/Translation.png` 作为嵌入资源打进 DLL（`-resource:`）。

---

## 5. 关键坑（精简）

1. **Juicy 样式重写 rect**：`ApplyCombinedStyle` 重应用 anchor/anchorMin/Max/pivot/position/
   width/height/min/preferred/useLayoutElement/padding。修法：`DetachRectStyle` 删这些实例样式
   属性 + `Styled.Remove` 清缓存，之后每帧写 RectTransform。
2. **`chat-input` 负高度**：stretch + 固定 height → 父高 1600 时 sizeDelta=-1552；每帧
   `EnforceStretch` 归零，并让样式 height 等于父高。
3. **输入文本双 padding**：`InputWidget.Padding` 已写 ChildLayout，不要再给 textViewport
   加同样 inset。行高/宽度变化要重建 ChildLayout/textViewport/textComponent 三 Rect +
   `ForceLabelUpdate`（0.5px 容差，初值 -inf）。
4. **两套 resize**：宽度 `ChatPanelResize`（ChatLayout.SetWidth），高度/位置
   `ChatInputResize`；共用 `ChatHeight`；拖动中各自 `_dragging` 跳过 LateUpdate，用静态
   `InputDragging/CornerDragging` 互斥（不能用时间戳窗口）；`OnEndDrag` 清标志并立即 Apply。
5. **`<line-indent>` 无效**：改空格缩进 + 像素逐字符换行；系统消息不缩进；`ChatLeftAlign` 顶格。
6. **富文本占位符**：私用区字符会被翻译服务删改/显示豆腐块；必须 ASCII `[[n]]`，`Restore`
   容忍 `[[ 0 ]]`/`[0]`/`【0】` 并清理旧残留。
7. **语言面板**：`TextWidget` 只解析 `TextAttributes`（无 anchor/width/height），Button 内
   Text 是 0×0；改程序化 `TextMeshProUGUI`；`GridLayout` 失败回退单列。
8. **输入框视觉**：圆角原贴图是 `@SpriteCircle256` + ppuTarget=Height，border 随行高变；实例
   样式里也有 sprite/ppuTarget，样式刷新会改回 → `DetachImageStyle` + 每帧
   `EnsureInputBackground`。0.3.7 起 256×256/radius80（4x 超采样 + 羽化），`ppuMult=4` 保持
   20 单位。发送键是唯一漏写 `type="Simple"` 的按钮 → 换程序化正圆；EN/发送键固定 TopRight
   40×40；手柄锚 `chat-background` 右下并用背景 sprite Mask 裁剪，只显示框内三角。
9. **12s 冷加载 = SP2Chinese**：GravyMenu 页里 `string` 配置值含大量中文（如
   `OpenAI/SystemPrompt` ~700 字）时，切页 Rebuild 触发 SP2Chinese 的 TMP 长中文处理，
   12–14s；改短文本/英文即秒开，禁用 SP2Chinese 也秒开。本插件**不做规避**（用户决定）；
   不 patch GravyMenu、不新建控件、不建全局类型缓存。issue 草稿
   `tempTest/ISSUE_SP2Chinese.md`；`GravyMenuFast/Fork`（反编译）不要用。`frame stall` 日志可定位。
10. **`AccessTools.TypeByName` 12s**：首次建全程序集全类型缓存。用 `FindType`（已加载程序集 +
    `Assembly.GetType`，Game.dll 优先，再短名扫）。**短名回退必须保留**：`ChatMessage` 在
    `Assets.Scripts.Flight.UI`，只按全名找会返回 null → 所有后端不翻译（0.3.1 回归）。
11. **GravyMenu Provider 下拉**：完全不 patch；每秒轮询可见 `GravyPanelScript`，深度优先找
    精确 label「翻译后端」的 TMP/TextWidget，**只认 label 自身 rect**（折叠 section 的 header
    不算、跳过未激活），点击时重扫；点击用 `Input.GetMouseButtonDown` + 矩形命中，打开
    `BackendMenu`。
12. **失败提示/重试**：独立 TMP 永远对不齐聊天文本 → 错误直接拼进行 RichText；截断用
    `GetPreferredValues` 二分到行宽；点击**不走 EventSystem**（行 TMP 吃 raycast），用
    `Input.GetMouseButtonDown` + `HitTestRow` 从新到旧命中，读该行当前原文；`Matches` 精确；
    行复用先解绑；`Retry` 立即清错误；pending 30s 兜底。聊天缓存**不能做前缀匹配**
    （0.3.9：`ok` 会命中 `ok server closing...` 的旧译文）。
13. **MyMemory 配额**：匿名 5000 字符/IP/UTC 日，带 `de=` 邮箱 50000；当天用尽后填邮箱
    **不会**恢复当天计数，只能等 UTC 0 点或换后端；日志
    `mymemory quota finished (de= attached=…)`。
14. **IndexTranslate**：官方公网 OpenAI 兼容接口，免 key；必须带 UA
    `Index-Translate-Client/1.0`；Qwen3.5 需 `enable_thinking=false`，只取
    `choices[0].message.content`；目标语言用中文名拼中文指令。
15. **服务器简介**：游戏用 `TextWidget.RichText`（不是 Text）写完整简介，
    `UpdateSelectedStatus` 先清空再拼接；`SyncText` 以 `RichText` 为“原文身份”（我们写 Text
    不影响它），切换/迟到结果都按它判断；Postfix 恢复译文。0.3.4 曾用可见文本判断导致串服。
16. **服务器名称**：`CreateListItem` 委托是 `Action<Widget, ListItem<T>>`，**第二参数是池包装**
    （`.ListItem` 才是 LobbyData），0.4.3 前按 `Name` 反射永远拿不到名称；选中行 class 是
    `list-item-selected`（不是 IsSelected）。`UpdateView` 每次重绘会**重设行文本**（可能重跑
    `CreateListItem`），所以只在结果到达时写一次会被下一帧覆盖，必须每帧重写：0.5.3 起
    `LateTick` 与 `UpdateView` Postfix 每帧调用 `RepaintRowNames()`（`HookCreateListItem`
    记录的 `Widget → 原始名称` 表，行复用即覆盖）和 `RepaintNames()`（按列表 TMP 当前文本查缓存
    兜底，并登记 `TranslatedNames` 供关闭时反查）。只写一次时“点刷新才变”就是这个原因。
17. **预翻译全部（0.5.0）**：`ListControl.Items` 收集所有 Name + 按 `UpdateSelectedStatus`
    格式重建的完整简介（`ServerVersion` 是 `System.Version`，`Settings` 是
    `Dictionary<string,string>`），名称优先 0.08s/个入队；`PrefetchInFlight` 与选中请求的
    `_pendingOriginal/_pendingName` 分离，**环只跟选中**，预翻译失败不关闭翻译。
18. **服务器设置页**：简介是 InputWidget，`OnEndEdit` 才保存（程序写 Text 不触发）；玩家在
    译文显示时点输入框再点别处会把译文写回 Steam Lobby → `OnServerDescriptionChanged` Prefix
    在“当前内容 == 我们的译文”时跳过；`UpdateFromSteamLobbyData` 重写后 Postfix 恢复。
19. **载具说明**：`CraftInstructionsScript`（XML `CraftInstructionsDialog`）的
    `_instructionsText`（TextWidget）与 `_showOnStart`（Widget，35×35）；按钮挂 dialog 根，
    与关闭按钮（XML 无 id，`class="btn btn-danger"`，取最右）等距放到勾选左侧
    （`HasClass` 找不到时回退 45）；说明被游戏重写时 `SyncText` 恢复。`SyncText` 必须用
    `_written`（本插件最后写入的文本）判断“是否我们自己写的”：只比 `_original` 会把译文
    误认成新原文，切回原文时不生效（0.5.3 修）。
20. **反向翻译失效**：聊天栏场景重建后 `ChatUi._script` 可能指向旧实例 → `ReadInput()` 空 →
    按键静默 return；`ChatUi.EnsureAlive()`（0.5s）重装。Rewired action 可能丢失 → 自定义
    绑定键失效；语言面板位置 clamp。0.5.5 起改为**跟随玩家实际
    聚焦的输入框**：`ChatUi.Tick()` 每帧从 `EventSystem.currentSelectedGameObject` 向上找
    `InputWidget`（`chat-input`）记为 `_lastChatInput`；`ReadInput/WriteInput/GetContext` 用
    `ResolveInput()`（聚焦框 → `_script` 的 `chat-input` → 扫描所有聊天栏、优先有文本的）。
    `EnsureAlive` 先跟随聚焦框所属的 `MultiplayerChatScript`，再用 `InjectedAlive()`
    （按钮/label/`chat-input` 是否还在）识别“script 还活着但注入物已被重建销毁”的情况；
    `CreateLanguageButton` 发现同名按钮时走 `RebindLanguageButton` 重绑 `onClick` 到当前
    `GetContext()`（旧闭包会用旧聊天栏的 context，面板建在不可见的 canvas 上，点了像没反应）。
21. **语言排除（0.5.4）**：`General/ExcludedLanguages`（逗号分隔，`zh-CN`/`en-US` 归一化成
    `zh`/`en`，缓存到 `SettingChanged`）。`LanguageDetector` 离线识别：Unicode 脚本
    （汉字/假名/韩文/西里尔/阿拉伯/泰/希伯来/天城文）优先，拉丁语系用停用词 + 变音字符
    （`ā`/`ş`/`ő`/`ș`/`ơ` 等），无特征短句按 `en`；结果有 512 条缓存。过滤是**两层**：
    `TranslationService.EnqueueCore`（非反向）直接拒绝请求，`TryGetVisible` 在显示/恢复时
    返回 false（配置改之前已缓存的译文也不再显示）。聊天/简介/名称/载具说明/设置页都改用
    `TryGetVisible`；各 `Start*` 先判 `LanguageFilter.IsExcluded` 早退，且只在 `Enqueue`
    返回 true 后才置 pending / 显示加载环（否则排除的语言会留一个 30s 超时环）。
22. **过滤配置组（0.5.6）**：`Filter/FullBlacklist`（整句黑名单，分号分隔正则，任一匹配
    整条不翻译）与 `Filter/FragmentBlacklist`（片段黑名单，默认 `@name`/`http(s)://`/`www.`，
    匹配片段替换为 `[[n]]` 占位，翻译后原样还原）。执行顺序：整句黑名单 → `\p{L}` 基础拦截
    （纯数字/符号/表情不翻译）→ 片段/富文本统一占位 → 发送 → 还原。实现在
    `TextFilter`（`ShouldSkip` 在 `EnqueueCore` 和 `TryGetVisible` 两处短路，避免旧缓存被显示）；
    `TranslateWithRetry` 用 `TextFilter.Protect/Restore` 取代原先只看富文本的
    `RichTextProtector.Protect`，片段与 TMP 标签共用一套 `[[n]]` 编号。正则无效只记警告并
    跳过，不会中断翻译；配置变更走 `SettingChanged → TextFilter.Invalidate()`。
23. **反向翻译自动模式（0.6.0）**：`Translation/ReverseMode`（manual/auto，默认 manual）。
    语言菜单顶部新增「反向翻译模式」标题 + 互斥按钮「自动/手动」（`mode-auto`/`mode-manual`，
    选中项 label 前缀 `●`）；XML 面板以 `MiddleCenter` 锚定，插入头部后 `position.y` 减
    `ModeHeaderHeight/2`（26）保持顶端不动、下方元素下移；IMGUI 回退同样在顶部加一行。
    自动模式：patch `MultiplayerChatScript.OnSendClicked` Prefix，读输入 → `AutoSend.Begin`
    （蓝圈 + `EnqueueReverse`）→ 返回 false 阻止本次发送；结果到达时
    `AutoSend.TryAcceptReverse` 先于 failure 分支执行——成功则写回输入框、反射调用
    `SendChatMessage(译文)`、清空输入；失败只重置状态（红圈由原路径绘制）不发送不清空；
    ESC（`Input.GetKeyDown`）取消 → 隐藏蓝圈、保留输入，迟到结果按 `_canceled` 丢弃；
    30s 超时同样丢弃结果。`_translating` 期间再次点发送被吞掉，避免发出未翻译文本。
    自动模式关闭 F7：`Plugin.Update` 用 `!AutoSend.IsAuto` 守卫 `TranslateInputPressed`。
24. **回车发送/换行键（0.6.1）**：所有用户发送都经过 `MultiplayerChatScript.SendChatMessage`
    （按钮：`OnSendClicked` → SendChatMessage；回车：`TMP_InputField.onSubmit` →
    `<OnWidgetInitialized>b__12_0` → SendChatMessage）。0.6.0 只 patch 了 OnSendClicked，所以
    回车绕过了自动翻译。0.6.1 新增 `SendChatMessage` Prefix：`AutoSend.IsSending` 放行
    （自己反射发送）；`OnSendClicked` 手动模式 `MarkFromButton`，被 Prefix `ConsumeFromButton`
    后放行（按钮不受换行/发送交换影响）；`NativeInputActions.NewLinePressed()` 为 true 时吞掉
    （换行键也会触发 TMP onSubmit，避免重复插入/发送）；`SwapNewLineAndSend` 开启时 Enter
    改为插入换行；自动模式下 `AutoSend.Begin(message)`。换行键注册为
    （0.6.2 起不再用 Rewired：`Translation/NewLineCombo` 默认 `Ctrl+Enter`，由 `HotkeyCombo`
    直接读 Unity 输入，原版按键页无法绑定纯修饰键组合）。`Plugin.Update` 在输入框聚焦且
    组合键按下时处理：默认插入 `\n`（按 `TMP_InputField.caretPosition` 插入并
    `ActivateInputField`），交换开启时改为发送（自动模式 `Begin`，手动 `SendNow`）；
    ESC 取消自动翻译时 `AutoSend.ShouldSwallowEscape()` + `PatchInputEscape`（Harmony patch
    `UnityEngine.Input.GetKeyDown(KeyCode)`）在翻译中/取消同帧把 Escape 返回 false，
    游戏侧边菜单/关闭聊天栏不会同时响应；`AutoSend` 自己读 ESC 时用 `_readingEscape` 绕过
    该 patch。语言下拉 `Tick` 在打开后 0.25s 内不判“点外”（布局未完成的 Rect 会误判，
    导致点模式按钮先被关闭）。
    0.6.4 追加：`PatchChatInputFieldUpdate`（Harmony patch `TMP_InputField.OnUpdateSelected`）
    在 TMP 处理按键前把聊天输入框强制成 `MultiLineSubmit`——游戏原来的 `MultiLineNewline` 让
    Enter 只插换行、永不触发 `onSubmit`，所以发送守卫/自动模式/组合键拦截全部失效，且
    `Ctrl+Enter` 会被 TMP 和我们各插一次（2 次）。`InsertNewline` 也检测光标前已是 `\n`
    时不重复插。语言下拉的关闭改由 `EventSystem.RaycastAll` 命中判断（点面板内任何 Graphic
    都算内部），不再依赖根 Rect（布局首帧为 0 会误判成点外）。`NewLineCombo` 改为下拉：
    Ctrl+Enter / Shift+Enter / Alt+Enter / Ctrl+Shift+Enter / KeypadEnter。
    0.6.5 修正：强制 `lineType` 会重建输入框并**全选当前行**（改行类型时 TMP 重置选区），而且
    Ctrl+Enter 全选、无法换行/发送。改为 `OnUpdateSelected` **Prefix 拦截 Enter 并返回 false**
    （跳过 TMP 当帧处理），自己处理：组合键 → 插入一次换行；`SwapNewLineAndSend` → Enter
    换行；否则 `ChatUi.SendDraft()`（自动模式 `Begin`，手动 `SendNow`）。不改 `lineType`、
    不调 `ActivateInputField`，选区保持；IME 组合中（`Input.compositionString` 非空）时放行，
    避免中文输入法用 Enter 确认候选词时误发送。
    0.6.6 修正：0.6.4 加的 `ChatUi.EnsureLineType`（每帧把 `lineType` 设成 Submit）**没有删掉**，
    而 `ChatInputResize.ApplyLines` 又按行数把它设成 `SingleLine`/`MultiLineNewline`——两者
    每帧互相覆盖，TMP 反复重建输入框并全选，`Ctrl+Enter` 的换行/发送都被吃掉。0.6.6 删除
    `EnsureLineType`，`lineType` 完全交回 `ChatInputResize`，Enter 只由 `OnUpdateSelected`
    Prefix 接管。`InsertNewline` 删掉“光标前是 `\n` 就不插”的判定（那是空行无法换行的原因）。
    `ChatUi.EnsurePlaceholderAlignment` 把占位文字设为 `TopLeft`（输入框向下长高时 Y 不动）。
    自动模式在 EN 标签第二个字母右上角画 7px 圆点（`ChatUi.EnsureAutoDot`，颜色取
    `_sendButtonImage.color`）。`NewLineCombo`/`SwapNewLineAndSend` 的 section 改为「按键」。
    0.6.8：蓝点改为蓝字——`EnsureModeLabelColor` 在自动模式把 EN 文字染成
    `_sendButtonImage.color`，手动模式恢复白色（`EnsureAutoDot`/`CreateAutoDot` 删除）。
    0.6.9：改为**蓝色描边**——`EnsureModeLabelOutline` 设 `_label.outlineColor =
    _sendButtonImage.color`、`outlineWidth=0.2`，文字保持白色；只在模式变化时应用（改
    outline 会重建 TMP 材质）。
    0.7.0：换回圆点并固定样式——`ChatUi.EnsureAutoDot` 用 `Color32(0x20,0x4A,0xFF)`、
    8×8（原 7），位置 `characterInfo[1].topRight + (3,3)`（原 +1/+1）；同时把
    `_label.outlineWidth` 归零，避免旧版描边残留。
    0.6.7 修正：0.6.5 加 `OnUpdateSelected` 拦截后，`Plugin.Update` 里的
    `HandleNewLineCombo()`（`IsPressed`）还在——同一次 Ctrl+Enter 被两处各插一次（2 次换行）。
    删除 `Plugin.Update` 的处理与 `ChatUi.HandleNewLineCombo`，换行/发送只保留
    `PatchChatInputFieldUpdate` 一个入口。
    `ChatUi` 每帧把 `lineType` 固定为 `MultiLineSubmit`，TMP 不再自己插入换行（0.6.1 的
    三连换行就是 TMP 和我们各插一次 + 组合键重复处理）。
    语言面板背景改为 `ChatUi` 的程序化圆角 sprite（20 单位、Sliced）+ `chat-background` 的
    `Image.color`，不再是直角黑框。

---

## 6. 待实机验证（0.7.0，精简）

1. 聊天：overwrite/bilingual/bubble、译文/原文、失败红叉左键重试（一次命中）/右键复制、
   反向 F7+EN 按钮+语言面板。
2. 输入框：1→多行行高/圆角固定 20 单位且平滑、滚动条仅溢出、发送键正圆、手柄只在框内、
   拖动停住不抖、松手无跳变。
3. 启动：`chat reflection ready (ChatMessage=True)`、`row add text='…'` 非空、6 个 patch；
   GravyMenu「简单翻译」页、后端下拉（点行任意位置、Spinner 回滚、折叠标题不误触）、
   12s 卡顿归因（`frame stall`）。
4. 服务器浏览器：标题栏按钮 40px 图标/62px 环/10px 线宽；开关灰/白；开启后**所有名称**
   自动/陆续变译文（不刷新列表）、简介缓存命中即时显示、环只跟选中、失败红环+浮窗；
   从长简介切到默认简介不串、关翻译全部回原文。
5. 飞行中服务器设置页：Server Name 后按钮、名称/简介切换、译文不被保存成服务器简介。
6. 载具说明：Craft Instructions 面板勾选左侧 35×35 按钮、与关闭按钮等距、译文↔原文
    点击即时切换（不用关面板）、换载具/重开面板正常。
7. 语言排除：`ExcludedLanguages=en` 后英文消息/简介/载具说明保持原文且日志无对应请求；
   中文/日文仍照常翻译；清空配置后恢复。检测器已用 27 条多语言样本做离线测试（27/27）。
8. 反向翻译长会话：多次进出飞行/换服务器后，输入框打字 + F7 仍能翻译写回；EN 按钮能打开
   语言菜单且面板在屏幕内可点；日志出现 `chat ui: following the focused input to a new chat
   bar` / `lang btn: rebound to the live chat bar` 即走了新路径。
9. 过滤：`FullBlacklist=^!` 时 `!xxx` 整条不翻译；纯数字/符号消息不翻译；默认片段黑名单下
   `hi @bob https://x.com` 译文里 @bob/URL 原样保留（日志里 API 输入是 `hi [[0]] [[1]]`）。
   `TextFilter` 的 20 项离线测试已通过。
10. 反向自动模式：语言菜单顶部标题+自动/手动按钮，切换后 `●` 跟着走且面板顶端位置不变；
    手动模式下点发送立即发出（不翻译）；自动模式下点发送先转蓝圈、译文到达后自动发出并
    清空输入；翻译中按 ESC 取消（输入保留、迟到结果不覆盖）；失败红圈时不发送不清空；
    自动模式按 F7 无反应；切回手动后 F7 恢复。
11. Enter 发送：默认配置下按 Enter 直接发送；自动模式下先翻译再发出（日志 `send guard: ...`）。
    0.6.5 由 `PatchChatInputFieldUpdate` 在 `OnUpdateSelected` Prefix 里接管 Enter（跳过 TMP
    当帧），不再改 `lineType`。
12. 换行：`Ctrl+Enter` **只插一次**换行、不选中整行、焦点保持；空行（连续两个换行）也能再插；
    `SwapNewLineAndSend=true` 后 Enter 换行、`Ctrl+Enter` 发送；中文输入法候选词确认不受影响。
13. 输入框占位文字「Chat/聊天」在 1→多行拖动时 Y 不变；自动模式 EN 第二个字母右上角有
    `#204AFF` 8px 圆点，切回手动消失。
13b. 飞行中服务器设置页的翻译按钮相对 `Server Name` 右缘：左移 27、下移 2。
14. GravyMenu 的「按键」组里有「换行键」「交换换行/发送键」。
13. ESC：自动翻译中按 ESC 只取消翻译，不打开/关闭游戏侧边菜单或聊天栏。
15. 语言下拉框：点「自动/手动」能正常切换并关闭；点面板外关闭；背景与聊天框同款。
16. 启动无 F8 设置窗；`UI/Hotkey`、`ReverseHotkey`、`NewLineHotkey` 配置不再出现。
17. 切输入框：其他模组/零件输入框的 `lineType` 不受影响（patch 只处理挂在 `MultiplayerChatScript` 下的 TMP）。
18. 其它：中文字体无方块；`BepInEx/plugins` 无重复 DLL。

---

## 7. 调试

- 读项目里的 `SimpleTranslation/LogOutput.log`（与游戏 `BepInEx/LogOutput.log` 硬链接）；
  文件停旧会话就 `mklink /H` 重建。
- 前缀：`SimpleTranslation:`、`[NativeInput]`、`[Debug]`（`LogRequests=true` 才输出）、
  `language menu:`、`input bg/viewport/layout:`、`send button:`、`resize:`、
  `backend menu/picker:`、`server description:`、`server settings:`、`craft instructions:`、
  `status overlay:`、`translate failed:`。
- 启动日志：6 个 patch、`[NativeInput] registered …`、`chat reflection ready`、
  `backend picker ready`；`frame stall XXXXms`（≥1s 帧）。
- 常见：无 `Loading [SimpleTranslation]` → 装错目录；`language menu: native open failed` →
  模板/样式；`translate failed` → 后端/代理/密钥；`name row not found` → 名称行定位。

---

## 8. 构建记录

| 版本/构建 | 说明 |
|---|---|
| `0.0.1`–`0.2.8` | 聊天翻译/三模式/失败提示/输入框布局与视觉/语言面板/MyMemory/后端下拉/FindType（详见 `git log`） |
| `0.2.9`–`0.3.3` | 完全不 patch GravyMenu（轮询 Provider 行/点击）；IndexTranslate；三角 Mask；ChatMessage 短名修复；点击分组标题误触修复；`frame stall` 日志 |
| `0.3.4` / `b8a581ef` | 服务器浏览器简介翻译（标题旁亮灰按钮/其他翻译配置组） |
| `0.3.5` / `e93a7973` | 修简介译文串服：用 `RichText` 判断描述变化，迟到结果丢弃 |
| `0.3.6` / `0a0bff5c` | 简介按钮移到标题栏右端 52/44；图标按 alpha bbox 裁剪 |
| `0.3.7` / `4d8f1e36` | 输入框圆角 4x 超采样（256/radius80/mult=4）+ 羽化 |
| `0.3.8` / `79d24676` | 服务器名称翻译（与简介共用按钮）；设置页名称/简介翻译；反向兜底（ReverseHotkey/EnsureAlive/clamp） |
| `0.3.9` / `a9095650` | 修短消息复用旧译文：缓存删前缀匹配 |
| `0.4.0` / `e0214c79` | 修名称被列表重绘覆盖（`UpdateView` Postfix）；切换服务器清空旧简介 |
| `0.4.1` / `5bd6aa62` | 图标 40px；加载环/失败红环浮窗；灰/白状态 |
| `0.4.2` / `478e1b53` | 名称 `LateUpdate` 兜底/匹配放宽/诊断 |
| `0.4.3` / `1c6eed20` | 包装 `CreateListItem`（`ListItem<T>` 解包）；环 +10px |
| `0.4.4` / `7453b1ce` | 安装包装后主动 `SyncName`+`UpdateView`；环固定线宽（62/10、42/6） |
| `0.5.0` / `0b2940cd` | 预翻译全部服务器名称/简介；环只跟选中 |
| `0.5.1` / `b6f3480b` | 开启/名称结果时主动 `RepaintList`（后证实 `UpdateView` 不重跑已存在行） |
| `0.5.2` / `82727acc` | `RepaintNames` 直写列表译名；载具说明翻译 |
| `0.5.3` / `c85424a4` | 名称每帧重写（`RowNames` + `LateTick`/`UpdateView` Postfix）；载具说明切回原文；按钮与关闭按钮等距 |
| `0.5.4` / `7320ef8c` | 语言排除黑名单：本地语言检测 + `Enqueue`/`TryGetVisible` 双层过滤 |
| `0.5.5` / `3f8fcb34` | 反向翻译跟随聚焦输入框；`EnsureAlive` 识别注入物被重建；语言按钮重绑 |
| `0.5.6` / `ba86d864` | 过滤配置组：整句黑名单/基础拦截/片段黑名单占位 |
| `0.6.0` / `50ae1952` | 反向翻译自动模式：发送先翻译、ESC 取消、失败不发送；语言菜单顶部模式按钮 |
| `0.6.1` / `d2588378` | 回车发送也走自动翻译；换行绑定键/交换开关；语言面板聊天框同款背景 |
| `0.6.2` / `0a355e68` | 去掉物理兜底与 F8 设置窗；换行改组合键；下拉选模式/点外关闭 |
| `0.6.3` / `68259d11` | ESC 取消自动翻译时吞掉游戏输入；纯 `Enter` 换行键失效；下拉首帧不误关 |
| `0.6.4` / `c75e5f28` | 强制聊天 TMP `MultiLineSubmit`（Enter 真正提交/发送）；下拉用射线判点外；换行键改下拉 |
| `0.6.5` / `d704f881` | 改为 `OnUpdateSelected` Prefix 拦截 Enter 并自行处理（不再改 lineType，避免全选） |
| `0.6.6` / `5b316445` | 删除残留的 `EnsureLineType`（与 `ChatInputResize` 打架/全选）；空行可换行；占位文字 Y 固定；自动模式蓝点 |
| `0.6.7` / `cdc562bc` | 删除 `Plugin.Update` 里与 `OnUpdateSelected` 重复的换行处理（Ctrl+Enter 双换行） |
| `0.6.8` / `7ef45266` | 飞行中服务器设置页翻译按钮左移 27/下移 2；自动模式指示由蓝点改为 EN 蓝字 |
| `0.6.9` / `008709b0` | 自动模式指示改为 EN 文字蓝色描边（文字保持白色） |
| `0.7.0` / `cc06e2bb` | 改回圆点：`#204AFF`、8px、字符右上角 +3/+3（最新） |

最新：`build/SimpleTranslation.dll`，257,024 字节，
SHA256 `cc06e2bb148655d808f7afd5052b3f668e6f7000abe9ad7d5222cdb36d914532`。

---

## 9. 下一步

1. 按第 6 节实机验证 0.6.8（重点：Enter/Ctrl+Enter 行为、自动模式蓝字、设置页按钮位置）。
2. 若名称仍不更新：看新日志 `server description: repaint names scanned=N painted=M`
   （N=0 表示 `ListControl.Rect` 下没扫到行）与 `craft instructions: close button lookup failed`；
   `RepaintRowNames` 依赖 `hooked ListControl.CreateListItem`，没装上则只剩 `RepaintNames`。
3. 若预翻译简介命中率低：对比日志里 `enqueue 'Game Version…'` 与点选时实际 `RichText` 的
   换行/Settings 顺序差异，修正 `BuildLobbyDescription`。
4. 若语言排除对某拉丁语短句漏判/误判：往 `LanguageDetector.BuildStopWords` 对应语言表里
   补该语言的常用问候/聊天词（检测器是纯启发式，没有模型文件）；同时更新
   `temp/` 离线样本或 `README` 的验证项。
5. 稳定后更新 README 验证清单；更新本文件版本与 SHA。

---

## 10. 测试产物（不随插件发布）

- `tempTest/`：给汉化作者的 PoC（GUID `com.sp2.temptest`，tab「简单翻译2」）；
  `[test] PocText` 长中文默认值复现 12–14s；`tempTest/ISSUE_SP2Chinese.md`。
- `SimpleTranslationTest/`：本插件测试副本（GUID `com.sp2.simpletranslation.test`，
  `SimpleTranslationTest.dll`，tab「简单翻译(测试)」）；`[Test]` 下 6 个 `Disable*` 开关在
  `PatchAll` 后 Unpatch；**不要和正式版同时启用**。
