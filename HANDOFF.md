# SimpleTranslation 交接文档

> 插件：SimplePlanes 2 聊天栏实时翻译（BepInEx 5 / Harmony）。
> 最新：版本 **0.5.2**，构建 `82727acc`（235,008 字节）。
> HANDOFF 最后修订：2026-12（0.5.2：名称直接按缓存重写；新增载具说明翻译）。
> 先读仓库根目录的 `SP2_BepInEx5_Plugin_Development_Guide.md`；本文只记录本插件的结论。

---

## 0.5 版本规则（必须遵守）

版本号 `主.次.修订`，**每段只能一位数字**：`0.0.1 → … → 0.0.9 → 0.1.0 → 0.1.1 → …`。
每改一次就递增末段，并：

1. 同步 `src/Plugin.cs` 的 `PluginVersion` 与 `SimpleTranslation.csproj` 的 `<Version>`；
2. `./build.sh`，确认 `build/SimpleTranslation.dll` 更新；
3. `git commit`（一句话说明改动）；
4. 更新本文的版本、构建记录、最新 SHA256；
5. 需要发布时生成 `dist/SimpleTranslation-X.Y.Z.zip`（`dist/` 已 gitignore）；
6. 提交前自动扫描**本次新增行**里的密钥/隐私（`.githooks/pre-commit`，已用
   `git config core.hooksPath .githooks` 启用）；已检查过的提交不重复扫描。
   命中会阻止提交，改值或把**人工确认过的**误报写进 `.githooks/secret-allow.txt`；
   紧急绕过用 `SKIP_SECRET_CHECK=1 git commit`。新克隆需重新执行一次
   `git config core.hooksPath .githooks`。

---

## 1. 环境与目录

| 项 | 值 |
|---|---|
| 游戏 | SimplePlanes 2（Windows x64），Unity 6000.3.20f1 |
| 加载器 | BepInEx 5.4.23.2（HarmonyX 2.9），进程 `SimplePlanes 2.exe` |
| 编译引用 | `<开发副本>/SimplePlanes 2`（`SimplePlanes 2_Data/Managed`） |
| 实机安装 | `<Steam>/steamapps/common/SimplePlanes 2/BepInEx/plugins/SimpleTranslation/` |
| 实机日志 | `BepInEx/LogOutput.log`；**已硬链接到 `SimpleTranslation/LogOutput.log`，排错直接读项目里这份**（同一 inode，内容与游戏目录一致） |

> 装错目录（装进开发副本）不会生效，日志里不会有 `Loading [SimpleTranslation]`。

```text
SimpleTranslation/
├─ SimpleTranslation.csproj
├─ build.sh / build.ps1 / install.ps1
├─ README.md / HANDOFF.md / LICENSE
├─ .githooks/            # pre-commit/commit-msg 密钥扫描（增量）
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
   │  ├─ BackendMenu.cs        # 翻译后端列表（原生面板 + IMGUI 兜底）
   │  ├─ GravyBackendPatch.cs  # GravyMenu Provider 行改成下拉（反射 patch）
   │  ├─ NativeInputActions.cs # Rewired 原版按键
   │  ├─ ServerDescriptionTranslation.cs # 服务器浏览器简介/名称翻译
   │  ├─ MultiplayerSettingsTranslation.cs # 飞行中服务器设置页名称/简介翻译
   │  ├─ TranslationIcon.cs    # 嵌入 Translation.png（染白 + bbox 裁剪）
   │  ├─ TranslationRing.cs    # 翻译按钮的加载环/红环/错误浮窗
   │  ├─ CraftInstructionsTranslation.cs # 飞行中载具说明翻译按钮
   │  └─ FontSupport.cs        # 中文 TMP fallback
   ├─ Translation/             # 缓存、服务、RichTextProtector
   │  └─ Providers/            # 8 个后端（google/indextranslate/mymemory/deepl/baidu/tencent/openai/custom）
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

### 2.3 GravyMenu（可选依赖，全反射访问）

| 成员 | 说明 |
|---|---|
| `GravyMenu.ConfigTab.AddEntry(MenuBuilder builder, ConfigEntryBase entry)` | 每个配置项一行；**0.2.9 起不再 patch**（0.1.8–0.2.8 的 Prefix/Postfix 是 12s 冷加载的唯一共因）；Provider 行靠每秒轮询扫描 `GravyPanelScript` 找 label=「翻译后端」的 TMP/TextWidget |
| `GravyMenu.MenuBuilder` | `Parent`(Widget)、`Text(label, value)`、`Buttons(List<(string, Action)>, class)`、`Template(name)`、`Group()`、`Header()` |
| `GravyMenu.GravyPanelScript.Rebuild()` | 重建当前页（选中后刷新行文字） |
| `GravyMenu` 面板根 `Empty` | pivot 是 **(0,1)**，XML `position` 表示**左上角**，不是中心（加半高会低 ~120px） |
| `AccessTools.TypeByName` | 首次调用构建「全程序集全类型」缓存，本游戏约 **12s**；改用 `AppDomain` 已加载程序集 + `Assembly.GetType` |

### 2.4 原版按键（Rewired）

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
- **状态提示**：聊天行翻译中无图标；失败时「× 报错」直接写进行 RichText——双语在译文行
  （与译文同缩进）、覆写在 `名字> ` 之后、气泡在译文气泡（tooltip）里。字号/行高/位置与
  普通消息完全一致，按实时行宽截断；**左键重试**（按行命中，见坑 19）、右键复制完整错误。
  反向翻译在 EN 按钮上叠加 100%→10% 渐隐蓝环，失败变纯红环，再按 F7 重试。
- **反向翻译**：输入框文本 → F7 → `ReverseTargetLanguage`（默认 en-US）→ 写回；结果不写缓存，
  成功后清 in-flight 以便再次触发。
- **7 后端**：OpenAI 兼容 / Google / DeepL / 百度 / 腾讯 / MyMemory（免密钥）/ 自定义 HTTP；
  `Translation/Proxy` 显式代理。MyMemory 单次 q 上限 500 字节（按 480 切分并保留分隔符），
  必须校验 `responseStatus`/`quotaFinished`（HTTP 200 也可能是错误文本），源语言 auto 用本地
  脚本探测，`MyMemory/Email` 作为 `de=` 把额度 5000 提到 50000。
- **聊天框布局**：`ChatLayout.DetachRectStyle` 删除实例样式中的 rect/padding 属性，
  `ApplyPanel` 每帧写 anchor/pivot/size/position；消息框高 = `ChatHeight - (InputLines-1)*LineHeight`，
  `LineHeight` 为 TMP 实测字体行高（约 26.88px），`ChatHeight` 是 1 行时高度。
- **输入框**：原生高 48，第 n 行高 = `48 + (n-1)*LineHeight`；`chat-input` 是 stretch，
  每帧 `EnforceStretch` 归零 `sizeDelta` 并同步样式 height；单行 `Left`、多行 `TopLeft`；
  行高/宽度变化时重建 `ChildLayout/textViewport/textComponent` 三个 Rect 再 `ForceLabelUpdate`。
- **滚动条**：仅多行且 `preferredHeight > viewport.height` 时显示/绑定。
- **输入框背景**：程序化 64×64 圆角矩形（20px border，Sliced）替换原贴图；
  圆角半径按 `pixelsPerUnitMultiplier` 换算成固定 20 画布单位，不再随行高变化；
  `chat-input` 自己的 `Image` 和 `InputWidget.Background` 都改（两者可能是不同组件）。
- **按钮**：EN 与发送键固定在输入行顶部 24px，每帧强制原始正方形尺寸；文本右侧 padding 100；
  发送键背景换成与 EN 相同的程序化正圆 + `Image.type=Simple`（XML 里只有它漏了 `type="Simple"`）。
- **缩放手柄**：30px 三角锚在可见聊天背景 `chat-background`（负 margin，外扩到面板 rect 之外）
  的右下角，每帧按背景实际角对齐，直角边与面板右/下边重合。
- **语言面板**：原生 Juicy 面板，标题/按钮全汉化（`en-US(美式英语)` 等），`GridLayout` 两列
  （失败回退单列），按钮文字用程序化 `TextMeshProUGUI` 添加（`TextWidget` 不支持 anchor）。
- **缩进**：`IndentAndWrap` 按像素插空格并逐字符换行；系统消息（name 为空）不缩进；
  `ChatLeftAlign` 可顶格。
- **字体**：检测已有中文 TMP fallback，否则从系统字体创建动态 `TMP_FontAsset`。
- **配置**：GravyMenu「简单翻译」页（`GravyMenuTab`），全部配置带 `gravy:section/label`。
- **后端选择**：GravyMenu 的 `Translation/Provider` 仍由原版建 Spinner 行；0.2.9 起
  `GravyBackendPatch` **完全不 patch GravyMenu**，改为每秒扫描可见的 `GravyPanelScript`
  （`Resources.FindObjectsOfTypeAll` + `_visible`），深度优先找文本为「翻译后端」的
  TMP/TextWidget，取行容器 rect；点击由 `Tick` 用 `Input.GetMouseButtonDown` + 矩形命中
  轮询，打开 `BackendMenu`。
  **下拉顺序 0.3.0**：Google → IndexTranslate → MyMemory → DeepL → 百度 → 腾讯 →
  OpenAI → 自定义；行内文字显示 Spinner 的当前值（`AcceptableValueList` 里存
  `Google`/`IndexTranslate`/… 混合大小写，配置里写小写也认）。
  锚点 x = 行左边缘 + 150、y = 鼠标位置；面板 pivot (0,1)，`position` 即左上角。
  `Translation/BackendPicker=false` 回原版 Spinner 点击；选中后写
  `Provider.Value = DisplayName(id)`（混合大小写）并 `GravyPanelScript.Rebuild()`。
- **服务器简介翻译（0.3.4）**：服务器浏览器 `ServerBrowserDialogScript` 的
  `_descriptionText`（`TextWidget`，widget id `server-description-text`）是简介正文；
  标题是同一面板 header 里的 `Server Description` Text。按钮为 dialog 根下的纯 UGUI 子节点
  （非 Widget，不参与 Juicy 布局），每帧贴标题右边缘（`preferredWidth` + 10px）；图标取
  `res/Translation.png` 嵌入资源，加载时把像素统一染成 222 灰（原图纯黑，
  `Image.color` 乘色仍是黑），alpha 保留。点击用 `Input.GetMouseButtonDown` + 矩形命中
  切换原文/译文；译文写入 `TextWidget.Text`（内部即 TMP.text）。`UpdateSelectedStatus`
  Postfix 在游戏重写原文后立即恢复译文；`SyncText` 每 0.15s 兜底检测描述变化/切换服务器。
- **服务器名称/设置页翻译（0.3.8）**：服务器浏览器标题旁按钮同时翻译**选中服务器名称**
  （`ListControl<LobbyData>.SelectedItem.Name`，写到选中行的 TextWidget）和简介；名称用
  `SelectedItem.Name`（游戏数据，不被我们的写入影响）判断切换，行回收后若文本既非原文也
  非译文则重新查找。飞行中 `MultiplayerSettingsPanelScript`：`_serverNameTextWidget`
  （TextWidget）+ `_serverDescriptionWidget`（InputWidget），按钮挂在 `Server Name` label
  父级、label 右缘 +6px；`UpdateFromSteamLobbyData` Postfix 恢复译文，
  `OnServerDescriptionChanged` Prefix 在显示译文时跳过保存。
- **预翻译（0.5.0）**：翻译按钮开启后，`PrefetchTick` 每 0.5s 用 `ListControl.Items` 收集
  全部服务器的 `Name` 和按 `UpdateSelectedStatus` 格式重建的完整简介文本
  （`Game Version: x\n` + `Settings` 的 `key: value\n` + `\nDescription`），名称优先、
  0.08s/个入队；`CreateListItem` 包装对每行名称查缓存并写译文，名称结果到达后
  `RepaintList()` 刷新所有行；切换服务器时 `SyncText`/`SyncName` 先查缓存，命中即显示，
  只有缓存未命中才发选中请求并显示加载环。预翻译结果不显示环、失败不关闭翻译状态。
- **载具说明翻译（0.5.2）**：飞行中 `CraftInstructionsScript`（XML `CraftInstructionsDialog`）
  的说明字段 `_instructionsText`（TextWidget，`craft-instructions-text`）会被游戏在打开/
  换载具时重写；`SyncText` 每 0.15s 检测并恢复译文。翻译按钮挂在 dialog 根、每帧用
  `_autoRect.TransformPoint(-43,0)` 放到 `show-on-startup-button`（35×35）左侧，
  按钮 35×35、图标 28、环 50/线宽 10（与服务器按钮同款）；状态与服务器浏览器独立。

---

## 4. 构建与安装

```bash
./build.sh                                   # Linux/CI，离线；dotnet build 会 NU1301
.\build.ps1                                  # Windows
.\install.ps1 -GameRoot "<Steam>/steamapps/common/SimplePlanes 2"
```

- `.cs/.csproj/.ps1/.md` 需要 UTF-8 BOM（`build.sh` 不带），批量编辑后补；
- 安装脚本把旧插件备份到 `BepInEx/SimpleTranslation-backups/`（**不能放 plugins 内**）；
- `install.ps1` 会打印**游戏目录已安装版本**与**本次安装版本**（读 DLL 的 AssemblyVersion，
  `build.sh` 从 `PluginVersion` 生成 `AssemblyInfo.g.cs` 注入；0.2.7 之前的构建显示 0.0.0.0）。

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
   `LateUpdate`，并用静态 `InputDragging`/`CornerDragging` 互斥抑制。
   **不能用「SupressUntil 时间戳」**：`OnDrag` 只在指针移动时触发，按住不动超过窗口后
   另一侧会用**旧配置**重排，表现就是停住瞬间框体抖一下、变大/变小一点。两个标志在
   `OnEndDrag`/`OnDisable`/`OnDestroy` 清除，`OnPointerDown` 互斥清对方，松手时立刻
   `ApplyLines`/`ApplySize` 一次，避免松手后 1 帧位移。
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
11. **输入框圆角**：原贴图是 `@SpriteCircle256` + `ppuTarget="Height"` 的 9-slice，border 按行高
    换算 → 圆角随高度变大。只换 sprite 不够：`chat-input` 的**实例样式里就有 `sprite`/`ppuTarget`**，
    任何样式刷新都会把贴图和 multiplier 改回去。最终：`ChatLayout.DetachImageStyle` 删掉
    `sprite/type/ppuTarget/ppuMultiplier/preserveAspect`，再用
    `multiplier = borderPx / (spritePPU/refPPU × 半径)` 把 20px border 固定成 20 画布单位，
    每帧 `EnsureInputBackground` 兜底。
    **0.3.7 圆角粗糙**：原生成纹理只有 64×64、radius 20（1 纹素=1 画布单位），UI 缩放到
    非 100% 时圆角被放大成阶梯；聊天框背景用的是游戏自带 sprite（有更高分辨率/过滤），
    所以对比明显。改为 **256×256、radius/border 80（4x 超采样）**，`multiplier` 自动变 4
    （80/(1×20)），显示半径仍是 20 单位但边缘有 4 纹素/单位；圆角用
    `alpha = clamp01(radius - distance)` 做 1 纹素羽化（放大后约 0.25 画布单位）。
12. **发送键不是圆**：`btn-flight` 的圆形靠 `type="Simple"`，聊天 XML 里菜单/聊天/重开按钮都显式
    写了，只有发送键没写 → 圆形贴图按 9-slice 渲染，四边被压缩成大方角（比其它按钮更扁）。
    修法：取按钮自身 `Image`，换成与 EN 共用的程序化正圆 + `type=Simple`，每帧复核
    （`EnsureSendButtonShape`；`btn-flight` 的 sprite 会被样式刷新改写）。
13. **手柄不贴边**：可见聊天框是 `chat-background`，样式 `margin="-5 -10"` 让它外扩到面板 rect 之外，
    面板自身又是圆角。手柄锚在面板 rect 右上/右下角就会内缩一圈。修法：`GetWorldCorners` 取
    `chat-background` 的右下角换算到面板本地坐标，每帧写 `anchoredPosition`。
14. **按钮/手柄**：EN 与发送键原 anchor MiddleRight，会随行高下移/被样式压扁 → 固定 TopRight
    + 每帧强制 40×40；缩放手柄 30px。
15. **F9 冲突**：F9 是游戏隐藏 UI，改用原版按键动作。
16. **IMGUI 无中文**：设置窗/回退菜单用英文标签；原生面板用 TMP（有中文 fallback）。
17. **装错目录**：见第 1 节；日志 `Loading [SimpleTranslation]` 是唯一判据。
18. **GravyMenu 的 Spinner / 冷加载 12s**：`AcceptableValueList` 只渲染成 next() 按钮，7 个
    后端点不过来。GravyMenu 是可选依赖、编译期不能引用 → 全反射 + Harmony patch
    `ConfigTab.AddEntry`。
    **冷加载 12s 的真凶是 `AccessTools.TypeByName`**：它首次调用会构建「所有程序集的所有类型」
    缓存，本游戏上约 12s；战雷式UI 战绩页也调它，所以谁先打开谁卡、冷加载一次后另一个不卡。
    现在改用 `FindType`（遍历已加载程序集 + `Assembly.GetType`，不建全局缓存）。
    `MenuBuilder.Buttons` 也换成了 `MenuBuilder.Text` 一行 + 自叠 UGUI 点击面（更轻，非必须）。
    选中后 `GravyPanelScript.Rebuild()`。GravyMenu 未加载时每 2 秒重试、15 次后放弃（保留原
    Spinner）。`Translation/BackendPicker=false` 可整体回退到 Spinner；日志
    `backend picker row took Xms` / `patched ... (Xms)` 用来核对耗时。
19. **失败提示位置 + 重试点击**：独立 TMP 标签永远对不齐聊天文本（字号/行高/缩进都不同）→
    把「× 错误」直接拼进行的 RichText：双语拼在译文行（与 `IndentAndWrap` 同款缩进）、
    覆写拼在 `名字> ` 之后（format 已带名字）、气泡放 tooltip。截断用 TMP
    `GetPreferredValues` 二分到当前行宽；聊天栏拖宽后延迟 0.25s `ApplyAll` 重算。
    点击**不走 EventSystem**：行的 TMP 文本也吃 raycast，UGUI 的 Button 会被跳过/延迟。
    但只改成 `Input.GetMouseButtonDown` 轮询还不够（0.2.3 仍报「越点越多直到失效」）：
    旧实现遍历全局 `States` 找命中的行，而 `States` 以原文为 key、成员是 Widget 引用；
    聊天行被复用时旧 state 仍指向同一个 Widget，遍历顺序固定 → 点击先被旧 state 吃掉，
    重试的是旧消息，于是每重试一次要多点几下，旧 state 堆满后彻底失效。0.2.5 起：
    - `ChatRowRegistry.HitTestRow` 从真实行列表（新→旧）命中矩形，读**该行当前**的
      `Original`，行复用后不会回答旧消息；`Add` 先把指向同一 Widget 的旧条目解绑；
    - `Matches` 只做**精确**匹配（原来的 `StartsWith` 双向匹配会把错误行写到相邻消息）；
    - `Retry` 立即 `ApplyOriginal` 清掉「× 错误」给点击反馈；`Enqueue` 返回 false 且缓存
      有译文时直接回填，否则保留 pending；
    - 卡住的 pending 30s 后回落为 `translation timed out` 失败行，可再次左键重试。
    气泡模式 `Apply` 也要重写行 RichText（原文），否则从其它模式切过来会残留错误行。
    右键仍会同时触发游戏自己的「切换鼠标控制」（Rewired 直接读设备，拦不住），但复制一定执行。
20. **GravyMenu 冷加载 12s（只在有下拉栏时出现；战雷式UI 战绩页同样）**：不是配置项
    数量 —— 0.1.7 及以前同样 50 项完全不卡；战绩页一直卡，且两个页面**谁先打开谁付这
    12s、后打开的就不卡**，是一次性全局初始化（`AccessTools.TypeByName` 的全程序集类型
    缓存）。0.2.9 起本插件**不再 patch GravyMenu 的任何方法**（0.1.8–0.2.8 的
    AddEntry/Build patch 是唯一随「加了下拉」出现的东西），Provider 行改为**每秒轮询扫描**
    （`Resources.FindObjectsOfTypeAll(GravyPanelScript)` + `_visible` + 递归找「翻译后端」
    文本），点击也是轮询；`ChatReflection` 的 `AccessTools.TypeByName` 在 0.2.8 已换
    `FindType`。所以本插件页现在既不 patch、也不新建控件、也不建类型缓存。
    战绩页自己的 `AccessTools.TypeByName` 本插件管不到。**0.3.2 实测：无 patch、无新增控件、
    无全局缓存，本插件页仍卡 14.21s**；保持本插件加载、只启用/禁用汉化对照：**禁用
    SP2Chinese 后本插件页秒开，所以 14s 是汉化插件（SP2Chinese）**，与 GravyMenu、本插件
    代码都无关。但 **tempTest（1–42 项）触发不了**，说明触发条件不是 GravyMenu 项数本身，
    而与本插件 tab 的**配置内容**（长中文描述/tooltip、输入框数量、section 数、配置类型）
    有关，尚未二分。本插件不需要为此改代码；不 patch GravyMenu 仍然是对的（避免再引入
    第二个一次性开销）。
    **副作用（0.2.8–0.3.0 的重大回归）**：把 `ChatReflection` 的 `AccessTools.TypeByName`
    换成 `Assembly.GetType` 时只按**全名**查找，而 `ChatMessage` 在 `Assets.Scripts.Flight.UI`
    命名空间里 → 返回 null → `GetMessageText` 全空 → `Enqueue` 不触发 → **所有后端都不翻译**
    （日志 `chat reflection ready (ChatMessage=False, eventArgs=False)`、`row add text=''`）。
    0.3.1 已修：短名回退（`Type.Name` 匹配，**Game.dll 优先**，仍不建全局缓存）。
21. **MyMemory「填了邮箱仍报 quota finished」**：`de=` 在 `QueryAsync` 里按
    `MyMemory/Email` 每次读取附加，代码本身是发的（日志 `mymemory quota finished
    (de= attached=...)` 可确认）。MyMemory 免费额度**按 UTC 日**计：匿名 5000 字符/IP，
    带邮箱 50000；**当天额度用尽后再填邮箱不会清零当天计数**，只能等 UTC 次日 0 点或换
    后端。`MyMemoryEndpoint`/`MyMemoryEmail` 已加进 Reload 监听（改完即重建 provider）。
22. **右下角缩放手柄的圆角**：0.2.8 的补角方块（画在背景上面、深色兜底）在亮场景是黑块，
    0.2.9 放背景下面仍不理想。**0.3.0 直接删除补角**，改成「三角只渲染与聊天框重叠的
    部分」：
    - 建一个 `SimpleTranslationResizeClip`（`Image` 用 `chat-background` 的 sprite +
      `Mask(showMaskGraphic=false)`），rect 复制背景的 anchor/pivot/offset；
    - 三角（30×30）reparent 到 clip 内、贴 clip 右下角，于是**只有圆角内的部分显示**，
      圆角外（天空）不再画半透明三角；
    - `FlushGrip` 只把三角 `anchoredPosition` 归零（clip 已与背景同 rect），不再做世界角换算。
    背景没有 sprite（纯色）时 Mask 形状是矩形，等同于矩形裁剪；日志
    `resize: grip clipped by chat background`。
23. **IndexTranslate 后端（免密钥免登录）**：Index-Translate 官方免费公网 API，OpenAI
    兼容：`POST https://index-translate.bilibili.com/v1/chat/completions`，model
    `Index-Translate-35B-A3B`，无需 key/登录。必要细节：服务在 WAF 后面，请求必须带官方
    客户端 UA `Index-Translate-Client/1.0`（可在 `IndexTranslate/UserAgent` 改）；模型是
    Qwen3.5 系，请求里带 `enable_thinking=false`，若服务端仍只回 `reasoning_content`
    则报错提示（只取 `choices[0].message.content`）。目标语言用中文名（简体中文/英语/…）
    拼中文指令，`temperature=0`、`max_tokens=1024`。
    **配置组**：`IndexTranslate/Endpoint`、`IndexTranslate/Model`、
    `IndexTranslate/UserAgent`，Bind 顺序紧跟 MyMemory 之后，所以 GravyMenu 里这组排在
    MyMemory 下面；F8 窗口切到 IndexTranslate 时也能改这三项。

24. **`ChatMessage` 这类 internal 类型必须按短名找**：`Assembly.GetType("ChatMessage")`
    只匹配全名，游戏类型都在 `Assets.Scripts.Flight.UI` 下，所以永远 null。`FindType` 现在
    先试全名（快路径），再按 `Type.Name` 扫短名、**先扫 `Game` 程序集**（`ChatMessage` 定义
    在那里），失败才扫其它程序集。日志 `chat reflection ready (ChatMessage=True, eventArgs=True)`
    是判据；`row add text='…'` 应为非空。
25. **点击分组标题误开下拉（0.3.2/0.3.3 修）**：两个叠加原因：
    1. `FindRow` 原来用 `Contains("翻译后端")` 匹配 label，但后端配置的**描述**（tooltip）
       也含「翻译后端」，tooltip 的 rect 覆盖整个面板 → 把 tooltip 当成行；
    2. 行容器取「父级」，而**折叠的 section** 仍保留内容节点，其容器 rect 包含 header
       → 折叠状态下点 header 命中（用户实测：首次点「翻译接口」标题、或下方分组都没展开时
       点「谷歌翻译」标题都会误触发；展开一次后 `ScanRow` 刷新又变好）。
    0.3.2/0.3.3：
    - label 必须**精确**等于「翻译后端」（容忍 ≤8 字符富文本包装，拒绝长描述）；
    - **只认 label 自身的 rect**（`FindRow` 直接返回 TMP 节点，不再向上找父级）——折叠时
      label 的 y 在 header 下方，点 header 不会命中；
    - `FindRow` 跳过 `!activeInHierarchy` 的节点；
    - 每次**点击时都 `RefreshRow()`**（Rebuild 后缓存 rect 可能指向已销毁/旧位置的行）。
26. **GravyMenu 0.3.1 只改了崩溃报告**（2026-12 检查，未改动）：相对 0.3.0 新增私有方法
    `CrashDetector.ReportedAsEarlierCrash`，报告文案多了「The game crashed last time (时间)」；
    类型/方法集合无增减，`GravyPanelScript`/`Widget`/`Rebuild`/配置页行结构都没变，README
    与 0.3.0 逐字节相同。所以 0.2.9+ 的轮询方案不受新旧版影响。
27. **14.21s 冷加载的精确原因（2026-12 定位）**：**GravyMenu 里 `string` 类型的配置项
    （界面上是输入框）的值包含大量中文时**，切换 tab 触发整页 `Rebuild` 会卡 12–14s；把该值
    改成短文本/英文就秒开；禁用 SP2Chinese 也秒开。所以是 **SP2Chinese 对 TMP 输入框长中文
    文本的处理**（逐字符词典/字体图集的一次性开销），与 GravyMenu、本插件都无关。
    复现：`OpenAI/SystemPrompt` 填 ~700 字中文提示词，切走再切回「简单翻译」页；
    `tempTest`（Mimic 短值）复现不了，是因为它的输入框值都是短文本/英文——把某个 `Item`
    的值改成一段长中文也能复现。
    本插件**不做规避**（用户决定）；给汉化插件的反馈见 `tempTest/ISSUE_SP2Chinese.md`。
    `GravyMenuFast`/`GravyMenuFork` 是反编译改的（侵权、效果不佳），不要用。
    0.3.3 的 `frame stall XXXXms` 日志可用于验证。
28. **服务器简介翻译（0.3.4/0.3.5）的四个坑**：
    1. **标题定位不能按文本匹配**：SP2Chinese 会把 `Server Description` 汉化，所以
       `FindTitle` 从简介文本向上走，取第一个“当前分支之外”的 TMP 标签（header），
       与文字无关；行容器里只有标题一个 TMP，命中稳定。
    2. **图标不能只改 `Image.color`，也要裁 bbox**：`res/Translation.png` 的 RGB 是纯黑
       （调色板 P），`Image.color` 是乘色，改成亮灰仍然是黑。必须
       `LoadImage → GetPixels32` 把 RGB 统一写成 222，保留 alpha（边缘抗锯齿），再
       `SetPixels32/Apply`。原图 1200×1200、图形 bbox 只有 (230,242)–(969,957)，不裁的话
       `Image` 里图形只占 IconSize 的 ~61%，看着很小；0.3.6 按 alpha bbox
       `Sprite.Create(texture, bboxRect, …)` 裁掉透明边。
    3. **游戏会重写简介原文**：`UpdateSelectedStatus` 用 **`_descriptionText.RichText`**
       （不是 `Text`）设置完整简介（Game Version + Settings + Description），并在开头先
       清空。只写一次译文会被覆盖 → Postfix 里立即 `SyncText()` 写回。
    4. **判断“换服务器”必须用 `RichText`，不能用 TMP/`Text`**：`RichText` 存在
       `TextWidget._richText` 字段里，只有游戏的 `set_RichText` 会改它；我们的
       `Text` 写入只改 `_text`/TMP.text。0.3.4 用可见文本比较，切到 B 后若游戏因
       `_richText` 未变而跳过刷新，TMP 仍显示 A 的译文 → `SyncText` 认为“没变化”，
       A 译文就留在 B 上（用户实测的串服务器）。0.3.5 改为 `ReadOriginalText()` 读
       `RichText`：它变化即新服务器 → 清 `_translation` 并重译；`TryAccept` 也用它
       校验迟到结果；被放弃的旧原文放进 `Abandoned`（≤16 条），结果到达时消费但不应用，
       避免失败状态漏进聊天栏。

29. **反向翻译“玩到一半失效”（0.3.8）**：
    1. 聊天栏会在场景切换时重建（日志 `language button installed` 多次）；`ChatUi._script`
       可能指向已销毁的旧实例 → `ReadInput()` 永远 null → 按翻译键静默 return（无加载图标）。
       0.3.8：`Plugin.Update` 每 0.5s `ChatUi.EnsureAlive()`，发现 `_script.Widget` 失效就
       `Resources.FindObjectsOfTypeAll<MultiplayerChatScript>` 找 active 实例并重新 `Install`。
    2. 加入服务器/重载输入数据后可能丢掉注入的 Rewired action → 自定义绑定键失效，而旧实现
       只回退固定 F7。0.3.8 新增 `Translation/ReverseHotkey`（默认 F7）物理兜底键；游戏内改过
       绑定就把这里改成同一个键。
    3. `ButtonScreenPosition` 对旧按钮 rect 可能算出屏幕外坐标 → 语言面板“按不出来”；
       现在 clamp 到屏幕内。
    4. `ChatUi.TranslateInput` 输入为空时也打 `reverse translate: input is empty`（Debug），
       下次先看日志判断是“键没触发”还是“输入为空”。
30. **服务器设置页写译文不能触发保存（0.3.8）**：`MultiplayerSettingsPanelScript` 的描述
    输入框绑定 TMP 的 `OnEndEdit`（不是 `onValueChanged`），程序写 `InputWidget.Text` 不会
    立即保存；但玩家在译文显示时点一下输入框再点别处会触发 `OnEndEdit`，
    `OnServerDescriptionChanged` 会把**译文**写回 Steam Lobby。0.3.8 用 Prefix 在“输入框
    内容 == 我们的译文”时跳过该方法；玩家编辑成新文本时照常保存。名称/描述会在
    `UpdateFromSteamLobbyData` 中被游戏重写，Postfix 立即 `SyncText()` 恢复译文。名称行按钮
    挂到 `Server Name` label 的父级（非布局组），位置 = label 右缘 + 6px。
31. **短消息复用旧长消息的译文（0.3.9 修）**：`TranslationCache.TryGet` 曾允许“前缀匹配”
    （缓存 key 以查询 key 开头就返回其译文），本意是兼容游戏把长消息截断后查询。实际
    `ChatReflection.GetMessageText` 返回完整原文，于是聊天里发 `ok` 会命中旧的
    `ok server closing thanks for coming`，显示“好的，服务器即将关闭，感谢光临”。
    0.3.9 删除前缀分支，只做精确 key 查找；`EnqueueCore` 的缓存判断也随之修正。
    以后**不要**在缓存层加模糊/前缀匹配（行匹配 `Matches` 也必须是精确的）。
    0.4.0 再加一道身份防线：`SyncName` 发现 `ListControl.SelectedItem.Name` 变化时清空
    `_original/_translation/_pendingOriginal`，避免默认简介（旧简介的前缀）在新服务器上继续
    显示旧译文。
32. **服务器名称翻译被列表重绘覆盖（0.4.0 修）**：列表行不是建一次就固定——
    `ListControl.UpdateView` 每次重绘都会对可见行调用 `CreateListItem`
    （`<RefreshListControl>b__24_0`），把名称 Text 重设回原文，所以 0.3.8 写入的译文下一帧
    就被覆盖。0.4.0 patch `ListControl<LobbyData>.UpdateView` Postfix，重绘后再写译文；选中
    行判断同时用 `Widget.IsSelected` 和 class `list-item-selected`
    （`UpdateSelectedStateOfPooledListItemWidget` 设置的是 class，不是 IsSelected）。
    0.4.2 再加兜底：`Plugin.LateUpdate` → `ServerDescriptionTranslation.LateTick()`，
    在 `ListControl.Update` 之后重写名称（Unity 的 LateUpdate 顺序保证）；名称匹配从精确
    改为“精确或包含”，找不到行时每 2s 输出一次 `name row not found for '…'`（Debug）。
    0.4.3 换成根本方案：反射包装 `ListControl.CreateListItem`（委托类型是
    `Action<Widget, ListItem<T>>`，**第二个参数是池包装 `ListItem<T>`，要取 `.ListItem`
    才是 LobbyData**），在行文本刚被原委托写好后立即替换成译文，并记住选中行的 Widget；
    翻译结果到达后直写该行，不再依赖文本搜索。0.4.2 的 LateUpdate/FindNameText 保留兜底。
    0.4.4 补关键一步：包装是在列表建好之后才安装的，旧行不会自己再调 `CreateListItem`；
    安装后主动 `SyncName()` + 反射调用 `UpdateView()` 重绘一次，包装才会为已存在的行执行
    并记录选中行 widget。选中服务器变化时也重绘一次。
33. **翻译按钮加载环/失败浮窗（0.4.1）**：复用反向翻译的 `StatusSpinner` + 环 sprite
    （`ChatStatusOverlay.RingSprite/TailRingSprite` 改为 internal）新建 `TranslationRing`：
    环挂按钮下、直径 = 图标 + 12（服务器浏览器 40+12=52，设置页 20+12=32）；翻译中显示
    渐变蓝环旋转，成功后 `Hide`，失败显示同尺寸红环 + 错误浮窗（黑色底/红字，挂 Canvas
    根、按钮下方 10px，避免被面板 Mask 裁剪）。图标纹理改为纯白，按钮 `Image.color`
    控制状态：不翻译灰 (0.55)、翻译白 (1.0)、悬停亮灰、失败红。
    0.4.4 线宽问题：0.4.1–0.4.3 直接缩放 64px 环 sprite，直径从 52→62 时线宽也跟着变粗；
    现在按目标直径重新生成纹理，`outer-inner` 固定（服务器 10px、设置页 6px），
    半径变化不再影响线宽。
34. **预翻译与“只翻译一个服务器”（0.5.0）**：0.4.x 只给当前选中服务器发请求，且
    `CreateListItem` 包装只对 `_nameOriginal` 那一行写译名，所以列表里只有一个名字会变。
    0.5.0 改为后台预翻译 `ListControl.Items` 的所有 Name/完整简介，名称缓存用于所有行的
    `CreateListItem`；简介按 `UpdateSelectedStatus` 的拼接格式重建（`ServerVersion` 是
    `System.Version`，`Settings` 是 `Dictionary<string,string>`），保证与 `RichText` 同 key。
    环与选中状态解耦：`_pendingOriginal/_pendingName` 只用于选中请求，预翻译用
    `PrefetchInFlight/PrefetchNameInFlight`，结果到达只更新缓存/刷新行，不显示环、失败也不
    关闭翻译；关闭翻译时 `RestoreOriginal` 里 `RepaintList()` 让所有行回到原文。
    0.5.1：首次开启翻译时列表行不会自己重走 `CreateListItem`，所以 `Toggle` 开启、
    `StartName` 缓存命中、选中名称结果到达后都主动 `RepaintList()`，否则要等列表自身刷新
    一次才显示译名。
    0.5.2：实测 `ListControl.UpdateView` **不会**为已存在的行重跑 `CreateListItem`，所以
    `RepaintList()` 并不能更新已有名称。改为 `RepaintNames()`：直接遍历 `ListControl.Rect`
    下的 TMP，`Translations.TryGet(tmp.text)` 命中就写译文；关闭时 `RestoreAllNames()` 按
    `TranslatedNames`（原文→译文）反查写回原文。`CreateListItem` 包装只负责新行。
35. **载具说明翻译（0.5.2）**：面板 `CraftInstructionsScript`（XML `CraftInstructionsDialog`）
    的说明字段 `_instructionsText`（TextWidget，`craft-instructions-text`），自动打开按钮
    `_showOnStart`（Widget，`show-on-startup-button`，35×35，tooltip “Show when an aircraft
    is loaded…”）。翻译按钮挂 dialog 根（不参与标题栏布局），每帧
    `_autoRect.TransformPoint(-(35+8),0)` 放到勾选按钮左侧；按钮 35×35、图标 28、
    环 50/线宽 10。`_instructionsText.Text` 被游戏重写时 `SyncText` 恢复译文；状态独立。

---

## 6. 待实机验证（0.5.2）

1. 拖动输入框高度 / 拖动右下角宽高，**按住不动**时框体应完全静止，松手也不应有 1 帧位移；
2. 发送键是否变为正圆，悬停/按下时不被样式打回方角；
3. 缩放手柄三角是否只显示在聊天框内（圆角外不再有半透明三角），拖拽仍正常；
4. 输入框从 1 行拖到多行，圆角半径是否保持不变（日志 `input bg: applied radius=20.0 … mult=4.000`，
   多行时再看 `ppuMult` 是否仍等于该值）；**圆角边缘应平滑，不应有 0.3.6 那种阶梯/毛边**，
   与聊天框背景的圆角质感一致；
5. 输入框滚动条只在文本溢出时出现，且多行溢出时能真正滚动；
6. 反向渐隐环/红环与 EN 按钮是否完全重合，失败红叉位置与点击重试；
7. 语言面板两列/汉化、GravyMenu 页面、缩进半格、预览行布局；
8. GravyMenu 里「翻译后端」行是否可点击（行文字显示 `Google`/`IndexTranslate` 等混合
   大小写）、点开列表能选中、选完行文字随 Rebuild 更新、重开菜单仍生效；
9. 下拉是否贴在「翻译后端」行正下方（左边缘 +150）、不透明黑底、没有标题；
   点该行**任意位置**都打开下拉；原版 Spinner 的 next 会被 `PollClick` 在两帧内回滚；
   本插件页冷加载是否不再卡（本版完全不 patch GravyMenu）；
10. 失败提示：双语在译文行（缩进/字号/行高与消息一致）、覆写在名字后、气泡在 tooltip；
    拖宽聊天栏时截断长度跟着变；**左键点失败行：第一次点就清掉错误行、每次重试都一次命中**
    （日志 `status overlay: retry '…' queued=true`）；右键复制（游戏右键切鼠标控制会同时触发）；
11. GravyMenu「简单翻译」页 50 项完整显示；若冷加载仍卡，说明 12s 在 GravyMenu 自身
    （本插件已无 patch/控件/TypeByName），需 GravyMenuFork/Fast 分帧；
12. 聊天框右下角：**没有**补角方块/黑块，三角只在与聊天框重叠处显示（Mask 裁剪）；
    若背景没有 sprite，裁剪等价于矩形（圆角处会露出一点三角）；
13. MyMemory：填 Email 后日志出现 `mymemory quota finished (de= attached=True)`（确认
    邮箱已随请求发送）；若仍报错说明当日 UTC 配额已用尽，需等重置或换后端；
14. IndexTranslate：选该后端直接翻译（无需任何 key），看 `[原文] => [译文]` 日志或聊天行；
    若失败，看 `translate failed:` 里的 `IndexTranslate HTTP …`（WAF/限流/非 JSON）；
    GravyMenu 里 `IndexTranslate` 配置组应排在 `MyMemory` 下面；
15. 启动后第一条聊天消息：日志 `chat reflection ready (ChatMessage=True, eventArgs=True)`，
    `row add text='…'` 非空，聊天气泡/译文正常——这是 0.3.1 修的回归，之前所有后端都不翻译；
16. 点击「翻译接口 / 常规 / 样式」这些**分组标题**时不应弹出后端下拉（尤其是**折叠状态**、
    以及下方分组都折叠时点「谷歌翻译」标题）；只有点「翻译后端」**文字**才打开；
    页面 Rebuild（选完后端）后立即再点一次也应正常。
17. 打开本插件 tab 时日志应出现 `frame stall XXXXms`（0.3.3 新增），用它的数值和前后日志
    确认 14.21s 落在 GravyMenu 构建的那一帧（本插件此时没有任何 patch/控件创建）。
    若报 HTTP 4xx/非 JSON，抓 `IndexTranslate HTTP …` 原文看是否被 WAF 拦。
18. 服务器简介（0.3.6）：打开服务器浏览器选中带简介的服务器，**标题栏右端**（不是紧跟
    标题文字）出现明显更大的亮灰方形按钮（52px 热区 / 44px 图标，贴 header 行右边缘
    内 8px）；点一下简介变译文（其余内容/换行保留），再点还原；**重点复测
    0.3.4 的串服问题：翻译 A 后依次点选多个描述明显不同的服务器，每个都应显示自己的
    简介/译文，绝不能显示上一台的译文**；再快速来回切换、在请求未返回时切换，也不串；
    按钮不遮挡标题文字；失败时按钮变红、再点重试；`OtherTranslation/ServerDescription=false`
    时按钮消失且简介回到原文；日志出现 `server description: patched …`（Debug）与
    `server description: […] => […]`。
19. 服务器名称（0.3.8）：服务器浏览器里点标题旁按钮后，**列表选中行的服务器名称也应变成
    译文**（与简介同一个按钮状态），再点还原；切换服务器时名称/简介各自跟随、不串；
    滚动/刷新列表后名称译文仍能恢复；同名服务器不应把非选中行的名称改掉。
20. 飞行中「服务器设置」页（0.3.8）：`Server Name` 文字右侧出现 26px 按钮，点击后名称和
    描述输入框都变成译文，再点还原；关闭/重开面板仍正常；**译文显示时点一下描述输入框再点
    别处，不能把译文保存成服务器简介**；反向翻译：加入服务器后按绑定键仍能翻译、EN 按钮
    能打开语言菜单；若自定义过绑定键，把 `Translation/ReverseHotkey` 改成同一个键。
21. 相似前缀消息（0.3.9）：先发 `ok server closing thanks for coming` 并翻译，再发
    `ok`、`yes` 等短消息，短消息应得到自己的译文（或重新请求），不能显示旧长消息的译文；
    聊天栏、服务器详情、设置页都不应出现“前缀串译文”。
22. 服务器名称/默认简介（0.4.0–0.4.3）：点标题按钮后选中行的名称应变译文（用英文长名验证），
    滚动/刷新列表后仍保持；从简介很多的服务器切到只有 `Game Version/PeacefulMode` 的
    服务器，必须显示当前服务器的新译文（不能沿用上一台），再切回原服务器也正常。
23. 翻译按钮（0.4.1）：服务器浏览器图标直径 40px、环 52px；设置页图标 20px、环 32px；
    点击后环旋转、完成消失；断网/错误后端时红环 + 按钮下方浮窗显示错误；不翻译灰、
    翻译白；切换服务器/关闭面板时环和浮窗不残留。
24. 预翻译（0.5.0）：开启翻译后不做任何切换，列表中多台服务器的名称应陆续变成译文
    （名称优先，简介随后）；点选任意服务器，简介立即可见译文（缓存命中，不出现加载环）；
    只有缓存未命中的当前服务器才显示环；某台预翻译失败不影响其它服务器、也不关闭翻译；
    关闭翻译后列表所有名称恢复原文。
25. 名称与载具说明（0.5.2）：打开服务器浏览器直接开启翻译、不刷新列表，名称也应立即/
    陆续变成译文；关闭后所有名称回原文。飞行中打开有说明的载具，Craft Instructions 面板
    “自动打开”勾选左侧出现 35×35 翻译按钮（灰），点击后说明变译文、按钮变白，再点还原；
    关闭/重开面板、换载具后仍正常；翻译中显示 50px 加载环，失败红环 + 浮窗。

---

## 7. 调试

- **读日志**：直接读项目里的 `SimpleTranslation/LogOutput.log`（与游戏 `BepInEx/LogOutput.log`
  是硬链接，同一份内容），**不要再去 Steam/本体目录找**。BepInEx 每次启动重写该文件；
  若这份停在旧会话，先 `ls -l` 看时间/链接数，断开就重建：
  `mklink /H LogOutput.log "<Steam>\steamapps\common\SimplePlanes 2\BepInEx\LogOutput.log"`
  （Windows cmd）或 `ln`（WSL）。
- 日志前缀：`SimpleTranslation:`、`[NativeInput]`、`[Debug]`、`language menu:`、
  `input resize:`、`input layout:`、`input bg:`、`input viewport:`、`send button:`、
  `resize: grip offset=`、`backend menu:`、`backend picker:`、`status overlay:`、
  `server description:`、`translate failed:`。
- `LogRequests=true` 才输出 `[Debug]` 和 `[原文] => [译文]`。
- 启动时打印 ChatPatches 的 6 个 patch 与 `[NativeInput] registered …`；GravyMenu 就绪后
  （不再 patch）打印 `backend picker ready (no GravyMenu patches; row found by polling)`。
- `frame stall XXXXms`（0.3.3，任何 ≥1s 的帧；用于确认 GravyMenu 切页/打开页面的卡顿）；
- `chat reflection ready (ChatMessage=…, eventArgs=…)`（首次聊天反射初始化）；
  `resize: grip clipped by chat background`（手柄裁剪安装，Debug）；
  `mymemory quota finished (de= attached=…)`（邮箱是否随请求发送）；
  `backend picker: row scan failed …`（扫描面板层级异常）。
  右键复制成功打印 `error copied to clipboard`。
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
| `0.1.3` / `3d556b26` | HANDOFF 精简重写（392→228 行），合并重复坑位、清理过时待办 |
| `0.1.4` / `7b63b7a7` | 发送键换程序化正圆（Simple）；手柄贴可见背景外角；输入框圆角固定 20 单位 |
| `0.1.5` / `41e4bb70` | 拖动停住不再被旧配置覆盖（时间窗抑制改互斥标志），松手立即落地 |
| `0.1.6` / `601d4145` | 新增 MyMemory 免密钥后端（500 字节切分、responseStatus/quotaFinished 校验、auto 源语言探测、de 邮箱） |
| `0.1.7` / `a49ac357` | 新增提交前增量密钥/隐私扫描（`.githooks` pre-commit/commit-msg），历史基线已扫 |
| `0.1.8` / `8ab1a356` | GravyMenu 翻译后端从 Spinner 改为点击展开列表（反射 patch AddEntry） |
| `0.1.9` / `05100106` | 失败提示按模式定位（双语译文行/覆写名字后/气泡 tooltip）、按实时宽度截断、右键复制；下拉贴行下方 + 75% 黑底 |
| `0.2.0` / `89f70eae` | 失败提示改为写进行 RichText（与消息同字号/行高/缩进）；下拉按按钮行 rect 定位 + 背景 Image 拉伸 |
| `0.2.1` / `2cdf9fd8` | 下拉改 Text 行 + UGUI 点击层（规避 Buttons 首次 12s）、去标题、程序化不透明黑底、锚点用鼠标 y；气泡模式重置行文本 |
| `0.2.2` / `4ba84b28` | 下拉锚点去掉半高补偿（低 125px）、点击面改行内透明 Image、`FindType` 替代 `AccessTools.TypeByName`（冷加载 12s）、新增 BackendPicker 开关与耗时日志 |
| `0.2.3` / `c3f86372` | 下拉右移 150、点击改为原始鼠标轮询（不再依赖 EventSystem/UGUI Button） |
| `0.2.4` / `db5b9068` | HANDOFF 补齐 GravyMenu API（2.3）、修正字节数/章节版本；仅文档，代码逻辑同 0.2.3 |
| `0.2.5` / `6c844f17` | 重试点击改按行命中（修「越点越多直到失效」）：行复用解绑、精确匹配、点击即时清错误、pending 30s 兜底；GravyMenu 高级项默认 `gravy:hidden`（50→15 行）修冷加载 12s，新增 `ShowAdvanced` 与 `gravy page build took` 归因日志 |
| `0.2.6` / `49a41a40` | HANDOFF 记录日志硬链接规则（排错直接读 `SimpleTranslation/LogOutput.log`）；仅文档，代码同 0.2.5 |
| `0.2.7` / `a3552b9c` | GravyMenu 下拉改 **Postfix 叠点击层**（不再替换/新建行，修 12s 冷加载）、回滚 0.2.5 的高级项隐藏；`install.ps1` 显示已安装/待安装版本（build.sh 注入 AssemblyVersion） |
| `0.2.8` / `4f66154b` | Postfix 改为**只记 rect、不创建任何 UGUI 控件**（点击走 Tick 轮询，修 12s 的控件来源）；`ChatReflection` 的 `AccessTools.TypeByName` 换 `FindType`（修另一处 12s 来源）；MyMemory 邮箱提示/`de=` 日志；右下角手柄加背景色直角补角 |
| `0.2.9` / `fc8d1331` | **完全不 patch GravyMenu**（每秒轮询扫描 Provider 行 + 点击轮询，修 12s 冷加载）；新增 IndexTranslate 免密钥后端（8 个后端，免密钥三个排最前）；右下角补角改到背景**之下**、自动取色/配置色、取不到不补 |
| `0.3.0` / `a2a2aff1` | 下拉顺序改 Google 第一；IndexTranslate 新增配置组（Bind 在 MyMemory 之后）；Provider 值/按钮文本支持混合大小写（`DisplayName`）；**删除补角**，三角用背景 sprite 做 Mask 只渲染与框重叠的部分 |
| `0.3.1` / `7758ba90` | 修 0.2.8 起的回归：`FindType` 短名回退（Game.dll 优先），`ChatMessage`/`ChatMessageEventArgs` 重新解析成功，所有后端恢复翻译 |
| `0.3.2` / `f161813d` | 修点击分组标题误开下拉：label 精确匹配（排除 tooltip 描述）、行容器按高度选、点击时总是重扫行 rect |
| `0.3.3` / `104c4def` | 误触发改为**只认 label 自身 rect**（折叠 section 不再把 header 算进去）、跳过未激活节点；新增 `frame stall Xms` 帧卡顿日志（定位 14.21s） |
| `0.3.4` / `b8a581ef` | 新增服务器浏览器**服务器简介翻译**：标题旁亮灰方形按钮（`res/Translation.png` 嵌入、像素染 222 灰）、点击切换原文/译文、`UpdateSelectedStatus` Postfix 防覆盖；新增「其他翻译」配置组 |
| `0.3.5` / `e93a7973` | 修 0.3.4 的串服务器：**用 `TextWidget.RichText`（游戏写入的原始字段）判断服务器/描述变化**，不再比较被译文覆盖的 TMP 文本；迟到结果按 RichText 丢弃并消费（不污染聊天状态） |
| `0.3.6` / `0a0bff5c` | 简介翻译按钮改为**标题栏右端**（header 行右边缘 -8px），按钮 52、图标 44；图标 sprite 按 alpha bbox 裁剪（原 1200 画布大留白让图形只占 ~60%） |
| `0.3.7` / `4d8f1e36` | 输入框圆角改 4x 超采样纹理（256×256、radius/border 80、`ppuMult=4`）+ 1px alpha 羽化，修圆角阶梯/粗糙（聊天框用游戏原 sprite，输入框原来只有 1 纹素/画布单位） |
| `0.3.8` / `79d24676` | 服务器浏览器**名称**翻译（与简介共用按钮）；飞行中「服务器设置」页名称/简介翻译（按钮在 Server Name 后）；反向翻译失效兜底（`ReverseHotkey` 物理键、聊天栏重建 `EnsureAlive`、语言菜单 clamp）；图标逻辑抽到 `TranslationIcon` |
| `0.3.9` / `a9095650` | 修聊天短消息复用旧译文：删除 `TranslationCache.TryGet` 的前缀匹配，只做精确 key 查找（`ok` 不再命中 `ok server closing …` 的旧译文） |
| `0.4.0` / `e0214c79` | 修服务器名称翻译被列表重绘覆盖（patch `ListControl.UpdateView` Postfix，选中行用 `list-item-selected` class）；切换服务器时按 `SelectedItem.Name` 清空旧简介译文；含 0.3.9 的缓存前缀修复 |
| `0.4.1` / `5bd6aa62` | 服务器浏览器按钮图标 40px；两个翻译按钮外套反向翻译同款加载环（图标+12），翻译中旋转、成功清除、失败红环 + 错误浮窗；不翻译图标灰、翻译白 |
| `0.4.2` / `478e1b53` | 服务器名称翻译在 `LateUpdate` 兜底重写（保证在 `ListControl.UpdateView` 之后）、名称匹配放宽为包含关系；找不到行时 Debug 输出 `name row not found` |
| `0.4.3` / `1c6eed20` | 改为**包装 `ListControl.CreateListItem`** 在行创建时直接写译名（第二个参数是 `ListItem<T>` 池包装，需取 `.ListItem.Name`），并记住选中行 widget 供结果到达后直写；两个翻译按钮加载环直径再 +10px（服务器 62、设置页 42） |
| `0.4.4` / `7453b1ce` | 安装 `CreateListItem` 包装后主动 `SyncName()` + `RepaintList()`（`UpdateView`）触发已存在行重绘；选中服务器变化时也重绘；环改为按直径生成纹理，**线宽固定**（服务器 10px、设置页 6px） |
| `0.5.0` / `0b2940cd` | 启用翻译后**预翻译列表中所有服务器名称与简介**（`ListControl.Items` 收集，名称优先、0.08s/个入队，简介按 `UpdateSelectedStatus` 格式重建完整文本）；列表行对任意名称写缓存译文，结果到达自动 `RepaintList`；切换服务器即时显示缓存译文；**加载环/红环只跟随当前选中服务器**（预翻译不显示环、失败不关闭翻译） |
| `0.5.1` / `b6f3480b` | 修“第一次开启翻译名称不更新、刷新一次才出现”：`Toggle` 开启、`StartName` 缓存命中、选中名称结果到达后都主动 `RepaintList()`，不再等列表自身刷新才走 `CreateListItem` 包装 |
| `0.5.2` / `82727acc` | 名称更新改为 `RepaintNames()` 直接遍历列表文本按缓存写译名（`UpdateView` 不会重跑已存在行的 `CreateListItem`，0.5.1 的 RepaintList 无效）；关闭时 `RestoreAllNames()` 恢复原文；新增**载具说明翻译**（`CraftInstructionsScript`，按钮在自动打开勾选左侧，35×35/图标 28/环 50）（最新） |

更早构建见 `git log`。最新：`build/SimpleTranslation.dll`，235,008 字节，
SHA256 `82727acc9472dd4d16939d11ce0428fbfe2ce526480992417d29d6a7f0c88207`。

---

## 9. 下一步

1. 按第 6 节实机验证 0.3.5，重点：**翻译 A 后切到简介不同的 B，B 不得显示 A 的译文**
   （0.3.4 的回归，0.3.5 改用 `RichText` 判断）；服务器简介按钮位置/亮灰图标/点击切换/
   失败变红；翻译在飞时切服务器不串译文；`OtherTranslation` 两个开关；
   折叠状态下点分组标题不再弹下拉；`frame stall` 日志落在哪一帧；
   `chat reflection ready (ChatMessage=True)`；GravyMenu 页是否**彻底不卡**；
   点「翻译后端」行开下拉、Spinner 值是否被回滚；右下角三角是否只剩框内部分；
2. 若简介按钮位置偏左/偏右：看标题 TMP 的 `preferredWidth` 与 `rect.width`（0.3.4 取
   `min(preferredWidth, rect.width) + 10px`），必要时改成按 `textInfo.lineInfo[0].length`
   或固定偏移；
3. 若游戏重写简介时仍能看到一帧原文闪动，把 `UpdateSelectedStatus` Postfix 换成
   Prefix（在游戏写入前不可行）或加快 `TextSyncInterval`（0.15s）；
4. 若 0.3.0 打开仍卡 12s：看 `chat reflection ready` 出现在哪一帧（若在打开页面时出现，
   说明还有代码路径
   提前初始化聊天反射）；此时抓完整 `LogOutput.log` 按时间点查 GravyMenu/其它插件；
5. 若手柄 `grip offset` 仍为 0（说明背景 rect 与面板一致），改为按 `chat-background` 的
   `margin` 反推外扩量；
6. 稳定后更新 README 验证清单。

---

## 10. 测试产物（不随插件发布）

- `tempTest/`：给汉化作者的 PoC 插件（GUID `com.sp2.temptest`，tab「简单翻译2」）。
  `[test] PocText` 是**唯一会保存到 cfg** 的输入框（默认 500 字中文 → 打开/切页即复现 12-14s）；
  `Count`/`Mix`/`LongDescriptions`/`Mimic`/`PatchTooltip` 是项数/内容实验开关。
  构建 `tempTest/build.sh`；精确原因见坑 27，issue 草稿 `tempTest/ISSUE_SP2Chinese.md`。
- `SimpleTranslationTest/`：本插件的测试副本（GUID `com.sp2.simpletranslation.test`，dll
  `SimpleTranslationTest.dll`，tab「简单翻译(测试)」）。`[Test]` 下 6 个 `Disable*` 开关在
  `PatchAll` 后 `Unpatch` 对应 patch；只在定位问题时用，**不要和正式版同时启用**。
