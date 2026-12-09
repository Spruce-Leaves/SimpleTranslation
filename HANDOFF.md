# SimpleTranslation 交接文档

> 插件：SimplePlanes 2 聊天栏实时翻译（BepInEx 5 / Harmony）。
> 最新：版本 **0.2.7**，构建 `a3552b9c`（144,896 字节）。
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
   │  └─ FontSupport.cs        # 中文 TMP fallback
   ├─ Translation/             # 缓存、服务、RichTextProtector
   │  └─ Providers/            # 7 个后端（openai/google/deepl/baidu/tencent/mymemory/custom）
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
| `GravyMenu.ConfigTab.AddEntry(MenuBuilder builder, ConfigEntryBase entry)` | 每个配置项一行；Harmony Prefix 可用 `__0`/`__1` 位置参数，返回 false 跳过原渲染（**0.2.7 改用 Postfix**：Prefix 跳过会新增原版页面从不创建的控件模板，首次打开卡 12s） |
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
- **后端选择**：GravyMenu 的 `Translation/Provider` 仍由原版建 Spinner 行（0.2.7 起不替换、
  不跳过 `AddEntry`，避免新增控件模板导致首次打开卡 12s）；`GravyBackendPatch` 用 **Postfix**
  在该行上叠一个几乎透明（alpha 0.04）的 UGUI Image+Button 作点击面，点行任意位置打开
  `BackendMenu`（7 个后端、无标题、当前项高亮、程序化不透明黑底、IMGUI 兜底）。行内文字
  仍是 Spinner 的当前值（英文 id）；锚点 x = 行左边缘 + 150、y = 鼠标位置；面板 pivot 是
  (0,1)，`position` 直接是左上角（不要再加半面板高度，否则低 ~120px）。
  `Translation/BackendPicker=false` 回原版 Spinner 点击；选中后写配置并
  `GravyPanelScript.Rebuild()`。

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
20. **GravyMenu 冷加载 12s（只在有下拉栏时出现）**：不是配置项数量 —— 0.1.7 及以前同样
    50 项完全不卡，用户实测对照也确认只有加了下拉之后才卡。根因是 `GravyBackendPatch` 用
    Prefix 跳过原版 `AddEntry`，再用 `MenuBuilder.Text`（更早是 `Buttons`）**新建一行**：
    该控件模板（`control-text` / `control-buttons`）原版配置页从不创建，首次
    `CreateWidgetFromTemplate` 要十几秒。0.2.7 起改 **Postfix**：原版 Spinner 行原样保留，
    只在其上叠透明 Image+Button 点击层 → 页面构建的控件集合与原版完全一致，12s 消失。
    0.2.5–0.2.6 曾用「高级项默认 `gravy:hidden`（50→15 行）」压时间，**0.2.7 已回滚**
    （`ShowAdvanced` 删除），配置页恢复全部选项。
    归因：`gravy page build took Xms`（patch `ConfigTab.Build`，>250ms）与
    `backend picker row took Xms`（Postfix 点击层，>50ms，正常应 <10ms）。

---

## 6. 待实机验证（0.2.7）

1. 拖动输入框高度 / 拖动右下角宽高，**按住不动**时框体应完全静止，松手也不应有 1 帧位移；
2. 发送键是否变为正圆，悬停/按下时不被样式打回方角；
3. 缩放手柄三角的直角边是否完全贴合消息框右/下边（日志 `resize: grip offset=…`，x 应约等于背景
   外扩量、y 为负）；
4. 输入框从 1 行拖到多行，圆角半径是否保持不变（日志 `input bg: applied radius=20.0 … mult=…`，
   多行时再看 `ppuMult` 是否仍等于该值）；
5. 输入框滚动条只在文本溢出时出现，且多行溢出时能真正滚动；
6. 反向渐隐环/红环与 EN 按钮是否完全重合，失败红叉位置与点击重试；
7. 语言面板两列/汉化、GravyMenu 页面、缩进半格、预览行布局；
8. GravyMenu 里「翻译后端」行是否可点击（文本行 + ▾）、点开列表能选中、选完行文字即时更新、重开菜单仍生效；
9. 下拉是否贴在「翻译后端」行正下方（左边缘 +150）、不透明黑底、没有标题；
   点该行**任意位置**都打开下拉（点击层吃掉原版 Spinner 的 next/prev）；冷加载不再卡，
   日志 `gravy page build took` 与 `backend picker row took` 均为小值；
10. 失败提示：双语在译文行（缩进/字号/行高与消息一致）、覆写在名字后、气泡在 tooltip；
    拖宽聊天栏时截断长度跟着变；**左键点失败行：第一次点就清掉错误行、每次重试都一次命中**
    （日志 `status overlay: retry '…' queued=true`）；右键复制（游戏右键切鼠标控制会同时触发）；
11. GravyMenu「简单翻译」页恢复为完整 50 项，且冷加载不再卡 12s；「翻译后端」行内仍显示
    原版 Spinner 的值（英文 id），点行弹出中文列表。

---

## 7. 调试

- **读日志**：直接读项目里的 `SimpleTranslation/LogOutput.log`（与游戏 `BepInEx/LogOutput.log`
  是硬链接，同一份内容），**不要再去 Steam/本体目录找**。BepInEx 每次启动重写该文件；
  若这份停在旧会话，先 `ls -l` 看时间/链接数，断开就重建：
  `mklink /H LogOutput.log "<Steam>\steamapps\common\SimplePlanes 2\BepInEx\LogOutput.log"`
  （Windows cmd）或 `ln`（WSL）。
- 日志前缀：`SimpleTranslation:`、`[NativeInput]`、`[Debug]`、`language menu:`、
  `input resize:`、`input layout:`、`input bg:`、`input viewport:`、`send button:`、
  `resize: grip offset=`、`backend menu:`、`backend picker:`、`status overlay:`、`translate failed:`。
- `LogRequests=true` 才输出 `[Debug]` 和 `[原文] => [译文]`。
- 启动时打印 ChatPatches 的 6 个 patch 与 `[NativeInput] registered …`；GravyMenu 就绪后打印
  `patched GravyMenu.ConfigTab.AddEntry (provider dropdown, Xms)`。
- `backend picker row took Xms`（>50ms，Postfix 叠点击层耗时，正常 <10ms）；
  `gravy page build took Xms`（>250ms，GravyMenu 整页构建耗时，冷加载归因）。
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
| `0.2.7` / `a3552b9c` | GravyMenu 下拉改 **Postfix 叠点击层**（不再替换/新建行，修 12s 冷加载）、回滚 0.2.5 的高级项隐藏；`install.ps1` 显示已安装/待安装版本（build.sh 注入 AssemblyVersion）（最新） |

更早构建见 `git log`。最新：`build/SimpleTranslation.dll`，144,896 字节，
SHA256 `a3552b9c8e52cf5f8ba5bc42996a17cfc2e9acdd18dadbdac7226d379d07b23a`。

---

## 9. 下一步

1. 按第 6 节实机验证 0.2.7，重点：失败行左键**连续**重试是否每次一次命中（看
   `status overlay: retry … queued=`）；GravyMenu 页是否**彻底不卡**（点「翻译后端」行
   能开下拉、行内显示的是 Spinner 原值）；
2. 若 0.2.7 打开仍卡 12s：看 `gravy page build took`——若它小，说明卡在 Build 之外，
   抓完整 `LogOutput.log` 按时间点定位（此时应已无新控件，需查 GravyMenu 自身或其它插件）；
3. 若手柄 `grip offset` 仍为 0（说明背景 rect 与面板一致），改为按 `chat-background` 的
   `margin` 反推外扩量；
4. 稳定后更新 README 验证清单。
