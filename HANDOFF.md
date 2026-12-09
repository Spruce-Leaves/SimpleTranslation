# SimpleTranslation 交接文档

> 插件：SimplePlanes 2 聊天栏实时翻译（BepInEx 5 / Harmony）。
> 最新：版本 **0.1.3**，构建 `3d556b26`（121,344 字节）。
> 先读仓库根目录的 `SP2_BepInEx5_Plugin_Development_Guide.md`；本文只记录本插件的结论。

---

## 0.5 版本规则（必须遵守）

版本号 `主.次.修订`，**每段只能一位数字**：`0.0.1 → … → 0.0.9 → 0.1.0 → 0.1.1 → …`。
每改一次就递增末段，并：

1. 同步 `src/Plugin.cs` 的 `PluginVersion` 与 `SimpleTranslation.csproj` 的 `<Version>`；
2. `./build.sh`，确认 `build/SimpleTranslation.dll` 更新；
3. `git commit`（一句话说明改动）；
4. 更新本文的版本、构建记录、最新 SHA256；
5. 需要发布时生成 `dist/SimpleTranslation-X.Y.Z.zip`（`dist/` 已 gitignore）。

---

## 1. 环境与目录

| 项 | 值 |
|---|---|
| 游戏 | SimplePlanes 2（Windows x64），Unity 6000.3.20f1 |
| 加载器 | BepInEx 5.4.23.2（HarmonyX 2.9），进程 `SimplePlanes 2.exe` |
| 编译引用 | `<开发副本>/SimplePlanes 2`（`SimplePlanes 2_Data/Managed`） |
| 实机安装 | `<Steam>/steamapps/common/SimplePlanes 2/BepInEx/plugins/SimpleTranslation/` |
| 实机日志 | `BepInEx/LogOutput.log` |

> 装错目录（装进开发副本）不会生效，日志里不会有 `Loading [SimpleTranslation]`。

```text
SimpleTranslation/
├─ SimpleTranslation.csproj
├─ build.sh / build.ps1 / install.ps1
├─ README.md / HANDOFF.md / LICENSE
└─ src/
   ├─ Plugin.cs           # 入口、Update、OnGUI、DebugLog
   ├─ PluginConfig.cs     # 全部配置 + gravy:label 中文标签
   ├─ Game/
   │  ├─ ChatPatches.cs        # 全部 Harmony patch（6 个）
   │  ├─ ChatDisplay.cs        # 格式化、缩进/换行、tooltip 文本
   │  ├─ ChatReflection.cs     # internal ChatMessage 反射
   │  ├─ ChatRowRegistry.cs    # 行记录、译文回写、失败提示
   │  ├─ ChatLayout.cs         # 删样式 rect 属性 + 每帧直写 RectTransform
   │  ├─ ChatPanelResize.cs    # 右下角拖宽高（30px 三角）
   │  ├─ ChatInputResize.cs    # 输入行数拖拽、行高、滚动条
   │  ├─ ChatUi.cs             # 输入框读写、EN 按钮、发送键、圆角背景
   │  ├─ ChatStatusOverlay.cs  # 失败红叉/报错、反向渐隐环
   │  ├─ LanguageMenu.cs       # 反向目标语言面板（两列、汉化）
   │  ├─ NativeInputActions.cs # Rewired 原版按键
   │  └─ FontSupport.cs        # 中文 TMP fallback
   ├─ Translation/             # 缓存、服务、6 个 provider、RichTextProtector
   └─ UI/SettingsWindow.cs     # F8 IMGUI 设置窗（GravyMenu 缺失时用）
```

构建产物：`build/SimpleTranslation.dll`（游戏 DLL 只引用、不打包）。

---

## 2. 已验证的游戏 API

### 2.1 聊天（`Game.dll`）

| 成员 | 说明 |
|---|---|
| `MultiplayerChatScript.FormatMessageRichText(name, message)` | private，唯一格式化入口，返回 `{Name}> {Message}` |
| `.CreateMessageWidget(ChatMessage)` | private，建行并 `SetIndex(0)` 插到 `chat-messages` |
| `.OnChatMessageReceived(object, ChatMessageEventArgs)` | private，新消息回调 |
| `.OnWidgetInitialized(Widget)` / `.SetOpen(bool)` | 初始化 / 开关聊天栏 |
| `ChatMessage` / `ChatMessageEventArgs` | **internal**，必须 `ChatReflection` 反射（字段 `MessageText/PlayerName/OwnerId/TimeStamp`） |

聊天栏 XML 要点：输入面板 `chat-open-visible`（MiddleLeft，450×@RowHeight），消息面板
`chat-open-visible`（TopLeft，495×300，`position 10 -65`）；`chat-input` 是 **stretch 锚点**；
消息行是单个左对齐 `Text`，格式 `[color]名字>[/color] 消息`；系统消息 `PlayerName=null`，
走 `ServerMessageFormat`。

### 2.2 Juicy Widget（`Jundroo.Packages.dll`）

- `Widget.Height/Width` 是 `Nullable<float>` 布局字段；`Widget.SetStyle(name,value)` 写实例样式；
- **样式刷新会重应用 `anchor`（`RectHelper.ApplyAnchor` 改 anchor/pivot）、`height/width`
  （`Widget.Height` setter 调 `SetSizeWithCurrentAnchors`）和 `position`** —— 直接改
  RectTransform 会被覆盖，必须 `DetachRectStyle` + 每帧写；
- `Widget._widgets`（private）：子 widget 列表，`[0]` 是最新插入的聊天行；
- `Widget.FindWidget/FindWidgetsByClass`、`Tooltip/TooltipPosition`；
- `IWidgetContext.LoadWidgetFromXml(string)` 的参数是**资源路径**；内联 XML 用
  `WidgetContext.LoadWidgetFromXml(XElement, Widget)`（反射调用），且需要
  `<Stylesheets><Stylesheet path="Xml/Styles" /></Stylesheets>`；
- `InputWidget`：`Text`、`Input`（`DraggableInputField : TMP_InputField`，含 `ChildLayout`、
  `textViewport`、`lineType`、`verticalScrollbar`）、`Padding`（`RectOffset`，setter 把 inset
  写到 `ChildLayout`）。

### 2.3 原版按键（Rewired）

patch `Rewired.InputManager_Base.Awake` Prefix，在 `UserData` 反序列化后、mapping 构建前
临时改 `actionIdCounter` 注入 action（id **92001/92002**，避开其他插件的 90001/91001–91004），
再 patch `GameInputs.IsActionInMapCategory` 放行 `Other` 分类。
默认键：设置 `F8`、翻译 `F7`；**F9 是游戏隐藏 UI，不能用**。

---

## 3. 当前实现（一句话一条）

- **捕获/显示**：`OnChatMessageReceived` Postfix → `Enqueue`；`FormatMessageRichText` Prefix
  替换正文；`CreateMessageWidget` Postfix 记录行，译文到达后 `BuildLayoutRichText` 回写。
- **模式**：`overwrite`（译文+tooltip原文）、`bilingual`（原文+缩进译文）、`bubble`（原文+tooltip译文）。
- **翻译服务**：后台线程 + `ConcurrentQueue` + LRU(1000) + 重试/超时；失败回传
  `TranslationResult(Error=…)`；`Enqueue` 返回是否真的入队（缓存/in-flight 时 false）。
- **状态提示**：聊天行翻译中无图标；失败在译文行最左侧显示红叉 + 单行截断报错，点击重试。
  反向翻译在 EN 按钮上叠加 100%→10% 渐隐蓝环，失败变纯红环，再按 F7 重试。
- **反向翻译**：输入框文本 → F7 → `ReverseTargetLanguage`（默认 en-US）→ 写回；结果不写缓存，
  成功后清 in-flight 以便再次触发。
- **6 后端**：OpenAI 兼容 / Google / DeepL / 百度 / 腾讯 / 自定义 HTTP；`Translation/Proxy` 显式代理。
- **聊天框布局**：`ChatLayout.DetachRectStyle` 删除实例样式中的 rect/padding 属性，
  `ApplyPanel` 每帧写 anchor/pivot/size/position；消息框高 = `ChatHeight - (InputLines-1)*LineHeight`，
  `LineHeight` 为 TMP 实测字体行高（约 26.88px），`ChatHeight` 是 1 行时高度。
- **输入框**：原生高 48，第 n 行高 = `48 + (n-1)*LineHeight`；`chat-input` 是 stretch，
  每帧 `EnforceStretch` 归零 `sizeDelta` 并同步样式 height；单行 `Left`、多行 `TopLeft`；
  行高/宽度变化时重建 `ChildLayout/textViewport/textComponent` 三个 Rect 再 `ForceLabelUpdate`。
- **滚动条**：仅多行且 `preferredHeight > viewport.height` 时显示/绑定。
- **输入框背景**：程序化 64×64 圆角矩形（20px border，Sliced）替换原贴图，圆角固定。
- **按钮**：EN 与发送键固定在输入行顶部 24px，每帧强制原始正方形尺寸；文本右侧 padding 100。
- **语言面板**：原生 Juicy 面板，标题/按钮全汉化（`en-US(美式英语)` 等），`GridLayout` 两列
  （失败回退单列），按钮文字用程序化 `TextMeshProUGUI` 添加（`TextWidget` 不支持 anchor）。
- **缩进**：`IndentAndWrap` 按像素插空格并逐字符换行；系统消息（name 为空）不缩进；
  `ChatLeftAlign` 可顶格。
- **字体**：检测已有中文 TMP fallback，否则从系统字体创建动态 `TMP_FontAsset`。
- **配置**：GravyMenu「简单翻译」页（`GravyMenuTab`），全部配置带 `gravy:section/label`。

---

## 4. 构建与安装

```bash
./build.sh                                   # Linux/CI，离线；dotnet build 会 NU1301
.\build.ps1                                  # Windows
.\install.ps1 -GameRoot "<Steam>/steamapps/common/SimplePlanes 2"
```

- `.cs/.csproj/.ps1/.md` 需要 UTF-8 BOM（`build.sh` 不带），批量编辑后补；
- 安装脚本把旧插件备份到 `BepInEx/SimpleTranslation-backups/`（**不能放 plugins 内**）。

---

## 5. 关键坑

1. **Juicy 样式重写 rect**：`ApplyCombinedStyle` 会重应用实例样式的 anchor/height/width/position。
   最终方案：`ChatLayout.DetachRectStyle`（反射取 `Widget.Style`，删除
   `anchor/anchorMin/anchorMax/pivot/position/width/height/min*/preferred*/useLayoutElement/padding*`，
   并 `Styled.Remove` 清缓存），之后每帧 `ApplyPanel` 直接写 RectTransform。
2. **`chat-input` 负高度**：stretch 锚点 + `flight-input` 样式固定 height → 父高 1600 时
   `sizeDelta=-1552`、rect 变负。每帧 `EnforceStretch` 归零；`SetHeightStyle` 让样式 height
   等于父高，避免刷新产生负值。
3. **输入文本双 padding**：`InputWidget.Padding` 已写 `ChildLayout`，不要再给 `textViewport`
   加同样 inset，否则文本被挤出框。`EnsureInputPadding` 直接驱动 ChildLayout offset。
4. **TMP 三 Rect 不跟随**：行高/宽度变化时 ChildLayout/textViewport/textComponent 不会自动更新，
   需 `LayoutRebuilder.ForceRebuildLayoutImmediate` + `ForceLabelUpdate`；触发容差 0.5px，
   初值 `-inf`，否则拖高时文本频闪。
5. **两套 resize**：宽度归 `ChatPanelResize`（`ChatLayout.SetWidth`），高度/位置归
   `ChatInputResize`；共用 `ChatHeight`（1 行时高度）基准；拖动中各自 `_dragging` 跳过
   `LateUpdate`，并用 `SuppressUntil`/`InputDraggingUntil` 互相抑制。
6. **`<line-indent>` 无效**：此 TMP 版本按异常单位解释；改为空格缩进 + 像素逐字符换行。
   系统消息（`PlayerName=null`）缩进为 0。
7. **富文本占位符**：私用区字符 `\uE000/\uE001` 会被翻译服务删改、TMP 显示成豆腐块。
   必须用 ASCII `[[n]]`，`Restore` 容忍 `[[ 0 ]]`/`[0]`/`【0】` 并清理旧残留。
8. **语言面板**：`TextWidget` 只解析 `TextAttributes`（无 anchor/width/height），Button 内
   `<Text>` 是 0×0；改为程序化 `TextMeshProUGUI`。`dialog` 模板缺失，用内置元素拼面板；
   `GridLayout` 预制体不一定存在，两列失败要回退单列。
9. **拖动灰条**：`LateUpdate` 每帧复核会覆盖拖动中的临时高度 → `_dragging` 期间跳过；
   行高按字体行高（不是 48）吸附。
10. **`chat-input` 的 padding-right**：样式值会在刷新时把 `Padding` 重置 → 每帧改 ChildLayout
    会触发 TMP 重排（输入/反向翻译卡顿）。`DetachRectStyle` 连 `padding*` 一起删。
11. **输入框圆角**：原贴图 9-slice border 128px，行比 border 矮时 Unity 压缩 border →
    圆角随高度变（胶囊）。改为程序化 20px border 圆角矩形。
12. **按钮/手柄**：EN 与发送键原 anchor MiddleRight，会随行高下移/被样式压扁 → 固定 TopRight
    + 每帧强制 40×40；缩放手柄 30px，直角边贴面板右下边。
13. **F9 冲突**：F9 是游戏隐藏 UI，改用原版按键动作。
14. **IMGUI 无中文**：设置窗/回退菜单用英文标签；原生面板用 TMP（有中文 fallback）。
15. **装错目录**：见第 1 节；日志 `Loading [SimpleTranslation]` 是唯一判据。

---

## 6. 待实机验证（0.1.2）

1. 反向渐隐环半径/红环与 EN 按钮是否完全重合，转动是否明显；
2. 失败红叉/报错在译文行最左侧的位置、截断长度与点击重试；
3. 输入框滚动条只在文本溢出时出现，且多行溢出时能真正滚动；
4. 发送键是否保持正圆、缩放手柄 30px 是否与右下边重合；
5. 输入框程序化圆角背景的颜色是否与原版接近（日志 `input bg: color=… sprite=…`）；
6. 语言面板两列/汉化、GravyMenu 页面、缩进半格、预览行布局。

---

## 7. 调试

- 日志前缀：`SimpleTranslation:`、`[NativeInput]`、`[Debug]`、`language menu:`、
  `input resize:`、`input layout:`、`input bg:`、`input viewport:`、`translate failed:`。
- `LogRequests=true` 才输出 `[Debug]` 和 `[原文] => [译文]`。
- 启动时打印 6 个 patch 与 `[NativeInput] registered …`。
- 常见排查：没有 `Loading [SimpleTranslation]` → 装错目录；`language menu: native open failed`
  → 模板/样式/XML；`inputRect=(…height=…)` → 输入框布局；`translate failed` → 后端/代理/密钥。

---

## 8. 构建记录

| 版本/构建 | 说明 |
|---|---|
| `0.0.1` / `faa6ab61` | 语言面板汉化、按钮固定顶部、文本避开按钮、圆角固定、版本规则 |
| `0.0.2`–`0.0.3` | 删 `chat-input` 样式 padding/anchor，修输入/反向翻译卡顿、清尺寸缓存 |
| `0.0.4`–`0.0.5` | 发送键最右、ChildLayout 直写、0.5px 容差、发布前清理 |
| `0.0.6`–`0.0.7` | README 客观化、许可证换 PolyForm Noncommercial 1.0.0 |
| `0.0.8` | 富文本占位符改 `[[n]]`，修颜色名字变方块 |
| `0.0.9`–`0.1.1` | 翻译状态提示（红叉/报错/重试、渐隐环、红环）；失败提示移到译文行最左侧 |
| `0.1.2` / `9914db31` | 蓝圈放大、滚动条仅溢出、发送键正圆、三角 4/3、程序化输入框圆角 |
| `0.1.3` / `3d556b26` | HANDOFF 精简重写（392→228 行），合并重复坑位、清理过时待办（最新） |

更早构建见 `git log`。最新：`build/SimpleTranslation.dll`，121,344 字节，
SHA256 `3d556b26fe73f70de1cb1467c815c55d0f08d7523fedf2bae4091eab4c66854d`。

---

## 9. 下一步

1. 按第 6 节实机验证 0.1.2；
2. 若圆角背景颜色与原版差异大，按原 Image 颜色/主题调 `PrepareInputBackground`；
3. 稳定后更新 README 验证清单（第 8 节）。
