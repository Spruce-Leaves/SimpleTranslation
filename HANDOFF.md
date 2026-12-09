# SimpleTranslation 交接文档

> 用途：新会话接手本插件时的完整上下文。基于本仓库实际代码、实机日志和反编译结果整理。
> 最后更新：2026-12-09，版本 `0.1.2`，构建 `9914db31`（121,344 字节）。

---

## 0. 一句话

SimplePlanes 2（BepInEx 5 / Harmony）聊天栏实时翻译插件，支持覆盖/双语/气泡三种模式、
6 种翻译后端、GravyMenu 设置页、原版按键热键、聊天框缩放、反向翻译。

**先读** `SP2_BepInEx5_Plugin_Development_Guide.md`（仓库根目录），本文只记录本插件的具体结论。

---

## 0.5 版本规则（必须遵守）

插件版本号从 **0.0.1** 开始，格式为 `主.次.修订`，**每一段只能有一位数字**（0–9）。

- 每做一次修改就递增最后一段：`0.0.1 → 0.0.2 → … → 0.0.9 → 0.1.0 → 0.1.1 → …`
- 每次版本更新都必须同步两处：`src/Plugin.cs` 的 `PluginVersion` 和
  `SimpleTranslation.csproj` 的 `<Version>`。
- 每次版本更新都必须 `git commit` 一次，提交信息用一句话简述本次更改；
  提交前先 `./build.sh` 并确认 `build/SimpleTranslation.dll` 已更新。
- 当前版本：**0.1.2**（对应构建 `9914db31`）。

---

## 1. 环境与目录

| 项 | 值 |
|---|---|
| 游戏 | SimplePlanes 2（Windows x64） |
| Unity | 6000.3.20f1 |
| BepInEx | 5.4.23.2（HarmonyX 2.9） |
| 进程 | `SimplePlanes 2.exe` |
| 开发副本（编译引用） | `<开发副本>/SimplePlanes 2` |
| **实机游戏目录** | `<Steam>/steamapps/common/SimplePlanes 2` |
| 实机日志（硬链接） | `BepInEx/LogOutput.log` |

> 重要：插件必须装到**实机 Steam 目录**的 `BepInEx/plugins/SimpleTranslation/`。
> 装到 `<开发副本>` 不会生效（实机日志里根本不会出现 `Loading [SimpleTranslation]`）。
> `install.ps1` 的候选路径已改成 Steam 优先，`<开发副本>` 放最后。

### 插件目录

```text
SimpleTranslation/
├─ SimpleTranslation.csproj
├─ build.sh / build.ps1 / install.ps1
├─ README.md / HANDOFF.md
├─ tools/                 # findtypes.py / typeflags.py（反编译辅助）
└─ src/
   ├─ Plugin.cs           # 入口、Update、OnGUI、DebugLog、ChatCanvas
   ├─ PluginConfig.cs     # 全部配置 + gravy:label 中文标签
   ├─ Game/
   │  ├─ ChatPatches.cs        # 全部 Harmony patch
   │  ├─ ChatDisplay.cs        # 格式化、缩进/换行、tooltip 文本
   │  ├─ ChatReflection.cs     # internal ChatMessage 的反射访问
   │  ├─ ChatRowRegistry.cs    # 行 widget 记录、译文回写
   │  ├─ ChatPanelResize.cs    # 右下角缩放（宽/高、三角图标）
   │  ├─ ChatInputResize.cs    # 输入框行数拖拽、多行、滚动条开关
   │  ├─ ChatUi.cs             # 输入框读写、圆形语言按钮、输入滑动条
   │  ├─ LanguageMenu.cs       # 反向翻译目标语言原生面板
   │  ├─ NativeInputActions.cs # Rewired 原版按键注册
   │  └─ FontSupport.cs        # 中文 TMP fallback
   ├─ Translation/             # 缓存、服务、6 个 provider
   └─ UI/SettingsWindow.cs     # F8 IMGUI 设置窗（GravyMenu 缺失时用）
```

构建产物：`build/SimpleTranslation.dll`（**不要**把游戏 DLL 放进发布包）。

---

## 2. 已验证的游戏 API（反编译 `Game.dll` / `Jundroo.Packages.dll`）

### 2.1 聊天

| 成员 | 可见性 | 说明 |
|---|---|---|
| `Assets.Scripts.Flight.UI.MultiplayerChatScript` | public | 飞行+设计师聊天栏脚本，挂在 `MultiplayerChat` widget 上 |
| `.FormatMessageRichText(string name, string message)` | private | 唯一格式化入口，返回 `[color=#ffffff]{Name}>[/color] {Message}` |
| `.CreateMessageWidget(ChatMessage)` | private | 用模板 `chat-message` 建行，`SetIndex(0)` 插到 `chat-messages` |
| `.OnChatMessageReceived(object, ChatMessageEventArgs)` | private | 新消息回调（入队翻译的挂点） |
| `.OnWidgetInitialized(Widget)` | override | 初始化完成（装 resize/语言按钮的挂点） |
| `.SetOpen(bool)` | private | 开关聊天栏（重新应用尺寸的挂点） |
| `.Widget` | public | `WidgetScript.Widget`，聊天栏根 widget |
| `ChatMessage` / `ChatMessageEventArgs` | **internal** | 无命名空间，必须反射（`ChatReflection`） |
| `Assets.Scripts.Multiplayer.ChatMessages` | public | `Messages` 列表 + `ChatMessageReceived` 事件 |

`ChatMessage` 字段：`MessageText` / `PlayerName` / `OwnerId` / `TimeStamp`。

### 2.2 聊天栏 XML（从 `SimplePlanes 2_Data/resources.assets` 提取）

```xml
<Constant name="ChatMessageFormat" value="[color=#ffffff]{Name}&gt;[/color] {Message}" />
<Style class="multiplayer-chat" anchor="TopLeft" width="640" height="@RowHeight" />

<Empty class="multiplayer-chat" script="MultiplayerChatScript">
  <Empty class="chat-open-visible" anchor="MiddleLeft" position="65 0" width="450" height="@RowHeight">
     <Input id="chat-input" class="flight-input" ... padding-right="50" />
     <Button class="btn btn-flight" anchor="MiddleRight" position="-5 0" width="40" height="40" onClick="OnSendClicked">
  </Empty>
  <Empty class="chat-open-visible" anchor="TopLeft" width="495" height="300" position="10 -65">
     <Image class="chat-background" ignoreLayout="true" />
     <ScrollView><VerticalLayout id="chat-messages" class="vertical-layout" childForceExpandWidth="true" /></ScrollView>
  </Empty>
</Empty>
<Style class="chat-message" allowRichText="true" allowLinks="true" fontSize="18" alignment="Left"
       color="@ColorLabelText" raycastTarget="true" />
<Template templateId="chat-message"><Text class="chat-message" ... /></Template>
```

要点：

- **输入框在消息框上方**（输入行 `MiddleLeft`，消息框 `TopLeft` 向下 65）。
- 输入面板宽 **450**，消息面板宽 **495**、高 **300**。
- `chat-input` 是 **stretch 锚点**（`anchorMin(0,0) anchorMax(1,1)`），高度由父面板决定。
- 消息行是**单个左对齐 Text**，格式 `[color]名字>[/color] 消息`。

### 2.3 Juicy Widget

| 成员 | 说明 |
|---|---|
| `Widget.Height` / `Widget.Width` | `Nullable<float>` 布局字段，**必须用它改尺寸** |
| `Widget.SetStyle(name, value)` | 写 `Style.Attributes[name]` + `SetDirtyFlag`，会被样式刷新重读 |
| `Widget.Rect` | `RectTransform`（直接改 `sizeDelta` 会被样式覆盖） |
| `Widget.FindWidget(id)` / `FindWidgetsByClass` / `FindDirectChildWidget` | 查找 |
| `Widget.Tooltip` / `TooltipPosition` / `TooltipDelay` | 悬停气泡；`TooltipPosition` = Above/Below/Left/Right |
| `Widget._widgets`（private） | 子 widget 列表，`[0]` 是新插入行（比 `transform.GetChild(0)` 稳） |
| `TooltipWidget.SetText(string)` | tooltip 文本 → TMP_Text；`ConfigureForWidget` 读 `Widget.Tooltip` |
| `IWidgetContext.LoadWidgetFromXml(string path, Widget parent)` | **string 是资源路径**（`ResourceLoader.LoadXml`），不是 XML 文本 |
| `WidgetContext.LoadWidgetFromXml(XElement, Widget)` | 内联布局的版本；接口只暴露 string 版，需反射调用 |
| `InputWidget.Text` | get/set 输入框文本 |
| `InputWidget.Input` | `DraggableInputField`（TMP_InputField 子类），有 `lineType` / `verticalScrollbar` |
| `InputWidget.Padding` | `RectOffset`，输入文本内边距 |

### 2.4 原版按键（Rewired 注入，参考其他插件的 `NativeInputActions.cs`）

- patch `Rewired.InputManager_Base.Awake` 的 Prefix（此时 `userData` 已反序列化、mapping 未构建）；
- `UserData.AddAction(actionCategoryId)` 前临时把 `actionIdCounter` 设成固定 id；
- 设 `_name/_descriptiveName/_userAssignable/_categoryId/_type=Button`；
- `KeyboardMap.AddActionElementMap()` 绑默认键（**Rewired.KeyboardKeyCode 按名字 `Enum.Parse`，不要用 Unity KeyCode 数值**）；
- patch `GameInputs.IsActionInMapCategory(mapCategoryName, actionName)`，让 `Other` 分类放行；
- action id 用 **92001 / 92002**（避开 SP2Chinese 的 90001、WarThunderUI 的 91001–91004）。
- 默认键：设置窗口 `F8`、翻译输入 `F7`（**F9 是游戏隐藏 UI，不能用**）。

---

## 3. 当前实现

- **消息捕获**：patch `OnChatMessageReceived` Postfix → `Translations.Enqueue(text)`；
  `Enqueue` 返回是否真的入队，命中缓存或已在飞行中时不显示转圈。
- **翻译状态**：聊天行翻译中不显示图标；失败时在**译文行最左侧**显示红色小叉 + 单行
  不换行、超长截断的报错，点叉或报错文本重试。反向翻译在 EN 按钮上叠加一个透明度 100%→10% 的渐隐蓝色圆环
  （旋转可见），失败变纯红圈，再按翻译键重试。`TranslationService` 失败时回传
  `TranslationResult(Error=...)`。
- **显示**：patch `FormatMessageRichText` Prefix → 替换 `message` 参数（覆盖/双语）。
- **行回写**：patch `CreateMessageWidget` Postfix → `ChatRowRegistry.Add`（用 `Widget._widgets[0]`），
  译文到达后 `Apply` 重新生成 RichText（`BuildLayoutRichText`）。
- **三种模式**：`overwrite`（译文 + tooltip 原文）、`bilingual`（原文 + 缩进译文）、
  `bubble`（原文 + tooltip 译文）。
- **翻译服务**：后台线程 + `ConcurrentQueue` + LRU 缓存（1000 条）+ 重试 + 超时；
  反向翻译不走聊天缓存（`TranslationResult.IsReverse`）。
- **6 个后端**：OpenAI 兼容 / Google / DeepL / 百度 / 腾讯 / 自定义 HTTP，配置切换。
- **代理**：`Translation/Proxy`（Unity Mono 不读 Windows 系统代理，必须显式填，如 `http://127.0.0.1:7897`）。
- **GravyMenu**：主插件 `GravyMenuTab = "简单翻译"`，配置项全部带 `gravy:section` / `gravy:label` 中文标签。
- **原版按键**：`SimpleTranslation_ToggleSettings`（F8）、`SimpleTranslation_TranslateInput`（F7）。
- **样式组**：气泡位置/字号/颜色、双语缩进、名字换行阈值、消息顶格、聊天框宽高、输入框行数。
- **聊天框布局**：`ChatLayout` 安装时删掉实例样式里的 rect 属性，之后每帧直接写
  RectTransform（anchor/pivot/sizeDelta/anchoredPosition）。两个拖拽把手共用同一基准：
  `消息框高度 = ChatHeight - (InputLines-1)*LineHeight`，`ChatHeight` 存的是"输入框 1 行时"
  的消息框高度；`LineHeight` 是 TMP 字体行高（不是 48）。输入行数与聊天框高度互相抑制，
  避免两边抢着写。
- **聊天框**：右下角三角把手（30px，4/3 原尺寸，直角边与面板右下边重合）拖宽高
  （`ChatPanelResize`）；输入框底部 8px 拖拽条改行数（`ChatInputResize`）。
- **输入框背景**：`ChatUi` 用程序化 64×64 圆角矩形（20px border，Sliced）替换原贴图，
  行高变化时圆角半径固定；滚动条只在多行且文本溢出时显示（`text.preferredHeight` 比较）。
- **按钮**：EN 与发送键每帧强制保持原始正方形尺寸，固定在输入行顶部 24px。
- **反向翻译**：输入框文本 → F7 → 目标语言（`Translation/ReverseTargetLanguage`，默认 `en-US`）→ 写回输入框；EN 圆形按钮打开语言面板。
- **字体**：检测 `TMP_Settings` 是否已有中文 fallback（复用 SP2Chinese），否则系统字体创建动态 `TMP_FontAsset`。

---

## 4. 构建与安装

```bash
# Linux/CI（推荐，离线可用；dotnet build 会 NU1301）
./build.sh

# Windows
.\build.ps1
```

```powershell
# 必须指向 Steam 实机目录
.\install.ps1 -GameRoot "<Steam>/steamapps/common/SimplePlanes 2"
```

- `.cs` / `.csproj` / `.ps1` / `.md` 需要 UTF-8 BOM（`build.sh` 不带）。每次批量编辑后要补 BOM。
- 安装脚本会把旧插件备份到 `BepInEx/SimpleTranslation-backups/`（**不能放 plugins 内**，BepInEx 会递归加载）。

---

## 5. 踩过的坑（重要）

1. **窗口打不开**：`Plugin.Update` 漏调 `Window.Tick()`（F8/F9 都没反应）。
2. **插件没加载**：DLL 装到了 `<开发副本>`，实机是 Steam 目录。看日志有没有 `Loading [SimpleTranslation]`。
3. **F9 冲突**：F9 是游戏隐藏 UI，已改用原版按键动作。
4. **`ChatMessage` internal**：不能直接引用，全部走 `ChatReflection` 反射。
5. **TMP `<line-indent>` 无效**：这个 TMP 版本把行缩进按异常单位解释（只有 1 汉字宽）。
   已改为**空格缩进 + 按像素逐字符手动换行**（`ChatDisplay.IndentAndWrap`）。
6. **`chat-input` 不能写 `Height`**：它是 stretch 锚点，写 `Widget.Height` 会产生
   `sizeDelta=(0,-1552)`、`height=-1504` 的负高度，导致文字/光标异常、拖动回弹。
   只能改父面板 `inputPanel.Height`。
7. **直接改 `RectTransform.sizeDelta` 会被 Juicy 样式刷新覆盖**（鼠标 hover 时恢复原样）。
   一律用 `Widget.Height` / `Widget.Width`（或 `SetStyle`）。
8. **两套 resize 抢高度**：`ChatPanelResize` 和 `ChatInputResize` 都写消息框高度 →
   统一约定：消息框高度 = `ChatHeight - (InputLines-1)*48`；`ChatPanelResize` 只算总高度，
   `ChatInputResize` 负责输入面板高度。
9. **`LoadWidgetFromXml(string)` 是资源路径**，不是 XML 文本；内联布局用 `XElement` 重载（反射调用）。
10. **`dialog` 模板缺失**：`WidgetException: Could not create widget from template <Instance templateId="dialog">`。
    原生语言面板已改成内置元素（`Empty + Image + VerticalLayout + Text + Button + Input`）。
11. **`Xml/Styles` 样式表**：`LoadWidgetFromXml` 内部新建空 `Stylesheet`，需要
    `<Stylesheets><Stylesheet path="Xml/Styles" /></Stylesheets>` 才有 `btn` 等样式。
12. **Google 免费端点 429**（代理 IP 限流）、**百度 54001**（APPID/密钥填错/填反、或高级版 IP 白名单）。
13. **翻译缓存 key 不含目标语言**：反向翻译结果不写缓存，避免和聊天翻译串。
14. **IMGUI 用英文标签**：游戏字体在 IMGUI 里没有中文，设置窗/回退菜单都用英文。
15. **Juicy 样式会重写 rect**：hover/开关动画/class 变化触发 `ApplyCombinedStyle`，
    重新应用实例样式里的 `anchor`（`RectHelper.ApplyAnchor` 会改 anchorMin/Max/pivot）、
    `height`/`width`（`Widget.Height` setter 调 `SetSizeWithCurrentAnchors`）和
    `position`。只写 `Widget.Height` 甚至 `SetStyle("height")` 都不够稳。
    最终方案（`ChatLayout`）：安装时用反射取出 `Widget.Style`，
    **删除** `anchor/anchorMin/anchorMax/pivot/position/width/height/min*/preferred*/useLayoutElement`，
    之后每帧 `ApplyPanel` 直接写 RectTransform；残留的 class 属性最多造成一帧偏差。
16. **`chat-input` 的负高度**：它是 stretch 锚点，但 `flight-input` 样式带固定 `height`，
    在父高 1600 时被应用成 `sizeDelta.y = 48 - 1600 = -1552`，父变矮后 rect 变负
    （日志 `height=-1264`）→ 文字/背景不显示。现在每帧 `EnforceStretch` 把 sizeDelta
    强制归零，并把 `TMP_InputField.textViewport` 重置为 stretch + widget padding。
17. **两套 resize 的高度基准**：`ChatInputResize` 和 `ChatPanelResize` 都减
    `(InputLines-1)*48`，但一个把"已减过"的 rect 当基准、一个再减一次 → 拖动瞬间少一截、
    多行时拖不动。现在统一从配置 `ChatHeight`（1 行时高度）算，拖角保存的是
    `rect.height + reduction`；两个把手各有一个"对方拖动期间不写入"的静态时间戳。
18. **语言面板按钮文本**：`TextWidget` 只解析 `TextAttributes`（没有 anchor/width/height），
    放在 Button（非 LayoutGroup）里的 `<Text>` rect 是 0×0 → 不渲染；`anchor="Stretch"`
    对 Text 也无效。现在 XML 里按钮不放 Text，面板创建后由 `AddButtonLabels` 给每个
    `ButtonWidget` 程序化加 `TextMeshProUGUI`（stretch 到按钮 rect），文本取 `Widget.Id`。
19. **输入框圆角**：背景 Image 是 Simple 拉伸，行高一大圆角跟着放大成胶囊。
    `ChatUi.PrepareInputBackground` 把它切成 `Image.Type.Sliced`（默认 sprite 有 9-slice
    border 时生效，日志 `input bg: border=...`）。
20. **输入框行高不是 48**：原版输入框 48px 里只有一行文字，行距约等于 TMP 字体行高
    （18px 字号约 21.6px）。正确公式是
    `行 n 高度 = (原版高度 - 字体行高) + n * 字体行高`，
    即 `原生高度 + (n-1) * lineHeight`。`ChatInputResize.LineHeight` 在安装时由
    `TMP_Text.fontSize * font.faceInfo.lineHeight / pointSize` 测得（日志
    `input resize: ... lineHeight=... nativeHeight=...`）。
21. **输入框文本被 padding 挤飞**：`InputWidget.Padding` 的 setter 已经把 inset 写到
    `TMP_InputField.ChildLayout`，不能再给 `textViewport` 加同样 padding，否则双重内缩，
    文本跑出输入框。现在 viewport 保持 offset 0，只让 ChildLayout 负责。
22. **拖动输入框时的高度被每帧复核覆盖**：`LateUpdate` 每帧按配置 `InputLines` 重写高度，
    拖动中的临时高度下一帧就被盖掉（表现为"灰条拖不动"）。`ChatInputHandle` 加 `_dragging`
    标志，按住期间 `LateUpdate` 跳过。
23. **拖动时闪烁**：两个把手都写输入面板/消息框的完整 rect，加上
    `sizeDelta` 与 `rect` 有 0.03px 级浮点差导致每帧 `SetSizeWithCurrentAnchors`。
    现在职责分离：宽度归 `ChatPanelResize`（`ChatLayout.SetWidth` 只改 x），
    高度/位置归 `ChatInputResize`；`ApplyPanel` 同时比较 `sizeDelta` 和 `rect`，容差 0.1px；
    `chat-input` 的实例样式 height 也同步为父高（`SetHeightStyle`），样式刷新不再产生负
    `sizeDelta`。
24. **拉高再缩回一行后文本错位**：TMP 的 ChildLayout / textViewport / textComponent 三个
    Rect 不会自动跟随 chat-input 的尺寸变化。`RebuildInputTextLayout` 在行高变化时对三者
    `LayoutRebuilder.ForceRebuildLayoutImmediate` 再 `ForceLabelUpdate`。
25. **译文缩进多一格**：`spaceWidth` 原用 `GetPreferredValues(" ")`（前后单空格会被 TMP 裁掉，
    测不准），改为 `("x  x" - "xx") / 2`；`indentSpaces` 再减 1（原来是
    `floor(indentPixels/spaceWidth)-1`，现在 `-2`）。
26. **系统消息不能缩进**：加入/离开等消息的 `PlayerName` 是 null，走
    `ServerMessageFormat`，本来就没有名字列。`IndentForName` / `IndentAndWrap` 现在
    `string.IsNullOrEmpty(name)` 时缩进为 0。
27. **隐藏输入框灰条**：配置 `Style/HideInputGrip`（标签"隐藏输入框拖拽条"）。实现是
    把 `Image.color.a` 设为 0 —— UGUI 的 raycast 只看 rect 不看 alpha，所以仍能拖动。
28. **输入文本对齐**：单行 `textComponent.alignment = Left`（垂直居中），多行 `TopLeft`；
    行高或宽度变化时重建 ChildLayout/textViewport/textComponent 三个 Rect 再
    `ForceLabelUpdate`，否则拉高/缩回或改宽后文本网格仍停在旧位置。
29. **按钮随输入框下降**：EN 语言按钮和发送按钮原 anchor 是 MiddleRight，输入行变高时
    锚点跟着下移。现在改成 TopRight + pivot(1,0.5)，距顶 24px 固定；样式刷新会重应用
    MiddleRight，所以 `ChatUi.EnsureFloatingButtons` 每帧复核。文本右侧 padding 提到 145px
    （覆盖发送按钮左边缘到右侧的距离），`EnsureInputPadding` 每帧恢复被样式重置的 padding。
30. **输入框圆角随高度变大**：背景 sprite 的 9-slice border 是 128px，输入行比 border 矮时
    Unity 会压缩 border，等效圆角 = 高度/2（胶囊）。`pixelsPerUnitMultiplier = 128/12`
    把角块压到 12px，圆角不再随高度变化。
31. **输入/反向翻译卡顿**：`chat-input` 的 `padding-right` 仍在实例样式里（XML 值 50），
    每次样式刷新都会把 `InputWidget.Padding` 重置成 50，而 `EnsureInputPadding` 每帧又改回
    145 —— 每帧改 ChildLayout 的 offset 就每帧触发 TMP 重排。现在 `DetachRectStyle` 连
    `padding*` 一起删掉；发送按钮也 `DetachRectStyle`，避免样式把 anchor 拉回 MiddleRight
    引发每帧 relayout。`SetHeightStyle`/`EnsureInputPadding` 都只在值真的不同时才写。
    删除样式属性时还要 `Styled.Remove(widget)`，否则缓存会以为尺寸已经写过而不再写回。
34. **富文本占位符不能用私用区字符**：`\uE000`/`\uE001` 在翻译服务里会被删除或替换，
    TMP 又把它渲染成豆腐块，于是 `<#4D754D>名字<#C8C8C8>:` 这类带颜色的名字翻译后变成
    `□0□1□:`。现在占位符改为 `[[0]]`，`Restore` 再用正则容忍 `[[ 0 ]]`/`[0]`/`【0】`
    等变体，并清掉旧版本残留的 `\uE000`/`\uE001`。
32. **发送按钮位置**：发送按钮保持原生 x（最右侧），EN 按钮在它左边 `-48`；文本右侧内边距
    取 100（EN 左边缘距右 88）。不要再把发送按钮往左挪。
33. **多行调高时文本宽度频闪**：`RebuildInputTextLayout` 的触发条件原用
    `Mathf.Approximately`（亚像素级），拖动时 rect 有微小抖动就会每帧重建，文本在全宽和
    避开按钮之间闪。现在容差 0.5px，且初值用 `-inf` 保证首帧必重建。

---

## 6. 未完成 / 待办（按优先级）

1. **输入框高度保持**：已改为 `SetStyle` 持久化 + 开关动画后 0.7s 内每帧复核
    （`ChatInputHandle.LateUpdate`），并把 `chat-input` 的样式高度同步为父高；
    **待实机验证**拖动/鼠标经过/开关聊天框是否保持。
2. **聊天框高度可拖动**：`ChatPanelResize` 与 `ChatInputResize` 现在共用
    `ChatHeight`（1 行时高度）基准，拖动角保存 `ChatHeight = rect.height + reduction`；
    **待确认**多行输入时向下/向上拖动都线性跟手。
3. **原生语言面板**：位置已贴按钮，按钮内 Text 已手工 stretch，**待实机验证**文字显示。
4. **缩进精确对齐**：当前 `floor(缩进像素/空格宽) - 1`，仍可能差半个空格；
   若要绝对精确，需要改成 `<pos>`/自定义行布局。
5. **输入框滚动条**：UGUI Scrollbar 已加，且只在行数 > 1 时绑定 `verticalScrollbar`；
   需确认多行溢出时能真正滚动。
6. **GravyMenu 页面**：`简单翻译` 页 + 中文标签已加，需确认条目显示和保存。
6.1 **翻译状态提示**：红叉/报错/反向渐隐环，**待实机验证**渐隐环半径是否与 EN 按钮一致、
    红圈大小、点击重试。
6.2 **0.1.2 视觉项**：滚动条仅在溢出时出现、发送键正圆、缩放三角 30px、输入框程序化
    圆角背景，均**待实机确认**；若背景颜色与原版差异明显，可再调 `PrepareInputBackground`
    的 `background.color`。
7. **反向翻译**：F7 写回输入框已验证（日志 `[测试] => [Test]`）；语言面板/按钮位置待实机调。
8. **原文自动换行时译文顶格**：已实现（`IndentAndWrap` 里比较原文宽与行宽）。
9. **预览行**（`chat-preview`）布局：目前也走 `BuildLayoutRichText`，但行宽不同，视觉待确认。

---

## 7. 调试

- 实机日志：`BepInEx/LogOutput.log`。
- 统一前缀：`SimpleTranslation:`、`[NativeInput]`、`[Debug]`、`language menu:`、
  `input resize:`、`lang btn:`、`translate failed:`。
- `LogRequests = true` 才输出 `[Debug]` 和 `[原文] => [译文]`。
- `GetPatchedMethods` 启动时会打印 6 个聊天 patch；原生输入会打印
  `[NativeInput] registered ...`。
- 常用排查点：
  - 没 `Loading [SimpleTranslation]` → 装错目录；
  - `language menu: native open failed: ...` → 看异常（模板/样式/XML）；
  - `[Debug] input resize: ... inputRect=(...height=...)` → 输入框布局是否正常；
  - `translate failed: ...` → 后端/代理/密钥。

---

## 8. 构建记录

| 构建 | 说明 |
|---|---|
| `7e09526a` | 修复 `Window.Tick` 漏调 |
| `ab470677` | 加 `[Debug]` 显示链路日志 |
| `8f827614` | 样式配置组 + 缩放 + 双语缩进 |
| `391751d0` | 反向翻译 + 语言按钮 + 双按键 |
| `00f6b221` | 原生下拉改为内置元素 |
| `23db0aeb` | 移除 `chat-input.Height`、固定基准行高 |
| `14caad48` | 样式持久化尺寸、统一高度基准、修 `chat-input` 负高度、语言面板文本 |
| `2245748f` | 直接驱动 RectTransform（删实例样式 rect 属性）、每帧校正、Sliced 输入框背景、程序化语言标签 |
| `f58ee826` | 输入行高改为 TMP 字体行高、修输入拖动、输入文本双 padding、语言面板改两列 |
| `c9f64a0c` | 语言面板两列加单列兜底（GridLayout prefab 缺失时回退） |
| `a6be03ab` | 修复拖动闪烁（宽度/高度职责分离）、拉高再缩回文本错位、缩进多一格 |
| `c54bf547` | 系统消息不缩进、隐藏灰条配置、输入文本垂直对齐/宽高变化重建 |
| `0.0.1` / `faa6ab61` | 语言面板完整汉化、按钮固定顶部、文本避开按钮、输入框圆角固定、版本号规则 |
| `0.0.2` / `4c9362ae` | 删除 `chat-input` 样式里的 padding/anchor，消除每帧布局重建导致的输入/反向翻译卡顿 |
| `0.0.3` / `59e80902` | `DetachRectStyle` 连同尺寸缓存一起清理，避免删掉样式后不再写回正确尺寸 |
| `0.0.4` / `0d32de63` | 发送按钮回到最右、文本内边距改为直写 ChildLayout、0.5px 容差消除多行调高时文本频闪 |
| `0.0.5` / `85df6299` | 发布前清理：移除反编译临时文件、脱敏本地路径、提交作者统一 |
| `0.0.6` / `3ec4ce2c` | README 改为面向公众的客观语气，修正过时的版本/方法数/按钮位置/缩进说明 |
| `0.0.7` / `1922f39c` | 许可证换成 PolyForm Noncommercial 1.0.0（CC BY-NC-SA 不适合软件），README 增加许可证章节 |
| `0.0.8` / `6b1f7dbb` | 富文本占位符从私用区字符改为 `[[n]]`，修复名字颜色标签被翻成一串方块 |
| `0.0.9` / `4c40aa80` | 新增翻译状态提示：红叉+报错单击重试 / 反向翻译按钮上的转圈与红圈 |
| `0.1.0` / `1cc653a0` | 聊天行不再显示加载转圈；反向转圈改为 100%→10% 渐隐的蓝色圆环，转动可见 |
| `0.1.1` / `631f4999` | 失败提示移到译文行最左侧：红叉 + 单行不换行截断错误信息 |
| `0.1.2` / `9914db31` | 反向蓝圈放大到按钮边缘、滚动条仅溢出时显示、发送键强制正圆、缩放三角 4/3、输入框背景改为程序化圆角矩形（最新） |

最新：版本 `0.1.2`，`build/SimpleTranslation.dll`，121,344 字节，
SHA256 `9914db3151ca8d74372e8d6bdf9612e190191685d1d0f235a866771abaa78efc`。

---

## 9. 下一步建议

1. 装最新 `c54bf547`，重点验证：拖动灰条不闪、拖完高度稳定、拉高再缩回 1 行后文本仍在框内、
   单行文本垂直居中、系统消息译文不缩进、隐藏灰条开关生效且仍可拖。日志新增
   `input layout: lines=... height=... base=... line=...`，可对照公式 `(48 - line) + lines * line`。
2. 看新日志 `input resize: grip installed ...`（新增 inputPanel/messagePivot）和 `language menu:`，
   若仍有负高度会直接反映在 `inputRect` 上。
3. 按日志修剩余 UI 细节（缩进半格、滚动条、面板位置）。
4. 全部稳定后补一次实机验证清单（README 第 8 节）。
