# EllenLauncher 体检报告（2026-12-20）

- 体检对象：`D:\Ellen.Launcher\Ellen.Launcher.exe`（已安装版 **7.3.0.1**，commit `8fb1763`），源码 `src/Ellen.Launcher/Ellen.Launcher`。
- 方式：真机启动已安装版做按钮级实测（UIA 坐标点击 + 截图 + DB 读证），配合源码静态审计与 `D:\Ellen.Launcher\ellendata\Userdata.db` / `startup-error.log` 取证。
- 说明：生产代码本次未做任何修改；实测时点了「我的角色 → 同步角色信息」（原神 / 绝区零各一次）和「养成计划 → 同步角色等级与天赋」一次，只动了角色缓存（正常刷新路径）。

---

## 0. 结论摘要

| 级别 | 问题 | 位置 |
| --- | --- | --- |
| P0 | **「角色更新失败」是假失败**：养成计划「同步角色等级与天赋」在没有需要变更的条目（`updated == 0`）时，与「压根没拉到角色」共用同一句提示 `未获取到可用于同步的角色详情` | `CultivationViewModel.cs:956-958` |
| P0 | **密码登录按钮必崩**：国服 `LoginByPasswordAsync` 是 `ValueTask.FromException(NotSupportedException)` 桩，未捕获 → 全局 UnhandledException → 异常窗 → 关窗即杀进程（12-20 03:13 日志已实锤） | `HoyoPlayPassportClient.cs:86-94`、`UserAccountPasswordDialog.xaml.cs:71` |
| P0 | **国服账号验证（邮箱验证码）也是桩**：`GetActionTicketInfoAsync / VerifyActionTicketPartlyAsync / CreateEmailCaptchaByActionTicketAsync` 全部 NotSupported，风控 1034 走到账号验证弹窗时同样崩 | `PassportClient.cs:266-278`、`UserAccountVerificationDialog.xaml.cs:61,78,84,104` |
| P1 | **3 个战绩页刷新无法取消**：深境螺旋 / 幻想真境剧诗 / 幽境危战的刷新服务接口根本没有 `CancellationToken`，离开页面后请求照跑，回来后继续写库/改绑定集合 | `SpiralAbyssService.cs:70-111`、`RoleCombatService.cs:70-89`、`HardChallengeService.cs:92-111` |
| P1 | **大量按钮路径不带取消令牌**：便笺刷新、签到全签、养成计划同步（`CancellationToken.None`）、旅人日记、抽卡 SToken、背包「计算器刷新库存」等 | 见 §3 |
| P1 | **所有 HTTP 客户端 `Timeout = InfiniteTimeSpan`，且 SocketsHttpHandler 默认 ConnectTimeout 也是无限**（只有下载客户端设了 30s）；叠加不带令牌的调用 = 请求可能永久悬挂 | `ServiceCollectionExtension.HttpClient.cs:33-43,66-141` |
| P1 | **后台即发即忘失败全静默**：`SafeForget` 只 Sentry capture，而本 fork 的 Sentry DSN 默认空（不上报） → 后台刷新/加载失败既无 UI 也无本地日志 | `TaskExtension.cs:12-28`、`LoggerFactoryExtension.cs:21-23` |
| P2 | 命令普遍只 catch `OperationCanceledException`，其余异常走 `AsyncRelayCommand` → UnhandledException → 异常窗 + 退出流程 | 多处，见 §4 |
| P2 | `EnkaClient` 只 `using` 了 response，没释放 `HttpRequestMessage`；图片缓存下载 `SendAsync` 无 token | `EnkaClient.cs:63`、`ImageCacheDownloadOperation.cs:115` |
| P2 | 重定向处理器在 `response.Dispose()` 之后读 `StatusCode`、丢 `Content` 不释放；重试依赖反射改 `HttpRequestMessage` 私有字段，升级 .NET 易碎 | `ServerDomainRedirectHandler.cs:38-47`、`RetryHttpHandler.cs:56`、`HttpRequestMessageExtension.cs:16-28` |

---

## 1. 「角色更新失败」：实测与根因

### 1.1 实测结果（7.3.0.1，账号 113307013）

| 操作 | 结果 |
| --- | --- |
| 我的角色 → 同步角色信息（原神） | **成功**。进度框 ~2s 消失，98 个角色重排刷新 |
| 我的角色 → 切换「绝区零」→ 同步角色信息 | **成功**。~2-3s，48 个代理人刷新 |
| 养成计划（项目“1”，原神 33 个条目）→ **同步角色等级与天赋** | 进度框「正在从米游社同步角色等级与天赋」结束后，右下角 InfoBar 报 **「未获取到可用于同步的角色详情」** |

这就是用户看到的“角色更新失败”。实测期间原神/绝区零两处角色拉取接口都正常返回，所以**接口没挂、元数据也没缺**。

### 1.2 根因（证据链）

1. `CultivationViewModel.SyncAvatarInfoByHoyolabGameRecordAsync`（`ViewModel/Cultivation/CultivationViewModel.cs:796`）：
   - 先 `UpdateDbAvatarInfosAsync(userAndUid, CancellationToken.None)`（837 行）拉角色写入缓存；
   - 再逐条比对计划条目（855-951 行）：
     - `characterMap.Count is 0`（849-853）→ 发 `ViewModelCultivationSyncAvatarInfoNoCharacter`（=“未获取到可用于同步的角色详情”）；
     - 循环内各种 `continue` 都只是 `++skipped`（含 **927 行 `IsSameLevelInformation`：当前值与计划 From 一致 → skip**、934 行「无消耗」→ skip）；
   - 循环结束后（956-958）：
     ```csharp
     InfoBarMessage message = updated > 0
         ? InfoBarMessage.Success(SH.FormatViewModelCultivationSyncAvatarInfoCompleted(updated, skipped))
         : InfoBarMessage.Information(SH.ViewModelCultivationSyncAvatarInfoNoCharacter);
     ```
     **`updated == 0` 也发“未获取到…角色详情”**，和“真的没拉到角色”完全同一个提示。
2. DB 取证（`D:\Ellen.Launcher\ellendata\Userdata.db`）：项目 `9D38F3C5-…`（原神）33 条 `AvatarAndSkill` 条目，`AvatarLevelFrom` 与 `avatar_infos` 里的当前等级逐条相等（Lv.20→70 等，实际 Lv.20），技能 From 也等于折算命座后的基础等级。即：**计划里的“当前值”已经是实际值，本次确实无任何可更新的字段**，于是 33 条全部走 `IsSameLevelInformation` → skipped=33、updated=0 → 命中上面那句误导文案。
3. 元数据对照（随包 `Resource/Metadata/Genshin/CHS`）：库里 105 个角色除旅行者/奇偶（有占位元数据）外都在元数据中，命座数与 `SkillDepot.Talents` 全对齐，武器 87 把、圣遗物 44 套均可映射——不存在“新角色未收录导致全跳过”的情况。

### 1.3 同一函数的次生问题

- `CancellationToken.None`（837 行；ZZZ 路径 1000/1014/1024/1083/1145 行）：同步期间关窗/切页无法取消，进度框锁 UI 直到所有请求结束。
- ZZZ 路径对每个条目 `FetchAgentDetailAsync` 固定 `Task.Delay(200)`，即使“仅等级不变”也会全量拉一遍详情（条目多时明显慢）。
- 893 行 `character.Skills.ToFrozenDictionary(s => s.SkillId, s => s.Level)`：若接口返回重复 `skill_id` 会抛 `ArgumentException`，命令无 catch → 异常窗。
- `skipped` 包含「已一致」「无消耗」「缺元数据」「取不到技能」等多种原因，却没有任何区分，用户看不出是“没变化”还是“出错了”。

### 1.4 建议修法

1. 结果提示三分：拉取/校验失败 → 错误；拉到但全部一致 → “已是最新（N 个条目无需更新）”；部分更新 → 现有的“已更新 X，跳过 Y”。
2. 同步调用换成 `CancellationToken`（VM 的 `CancellationToken`），并让进度框可取消。
3. 单条跳过时按原因计数/日志，避免“无声跳过”。

---

## 2. 请求回收（取消 / 资源释放）总览

### 2.1 网络层本身是回收的（✅）

- 所有走 `HttpRequestMessageBuilder.SendAsync` 的请求：`HttpContext` 同时持有 `Request` + `Response`，`using (context)` 内发送并在 `Dispose` 中**双双 Dispose**（`Web/HttpContext.cs:23-27`）。
- `HttpContent` 反序列化在 `using` 内完成，离开作用域后响应体释放。
- 元数据/图片下载、`GachaEventAutoUpdater`、`UpdateManifestClient` 等直接使用 `HttpClient` 的地方大多是 `using` 请求 + 响应，并带 `CancelAfter` 超时。

### 2.2 按钮 → 请求回收一览（按页面）

| 页面 / 按钮 | 命令 → 请求链路 | 取消令牌 | 结论 |
| --- | --- | --- | --- |
| 我的角色·同步角色信息（原神） | `RefreshByHoyolabGameRecordAsync` → `UpdateDbAvatarInfosAsync(token)` → 4 个接口 | VM `CancellationToken` + `refreshTokenProvider` | ✅ 可取消、旧请求作废；实测成功 |
| 我的角色·同步角色信息（绝区零） | `LoadZZZRolesAsync(forceRefresh)` → `GetZZZUserGameRolesAsync` / `GetZZZAgentsAsync` / `GetZZZAgentInfoAsync` | VM `CancellationToken` + 代次守卫 `IsCurrentZZZLoad` | ✅ |
| 养成计划·同步角色等级与天赋 | `UpdateDbAvatarInfosAsync(None)`；`SyncZzzAvatarInfoAsync` 全链路 None | ❌ 无 | 不可取消；`updated==0` 文案误导 |
| 养成计划·同步库存（计算器） | `InventoryService.RefreshInventoryByCalculatorAsync` → `PromotionDeltaFactory`（`GetAllAvatarsAsync`/`GetAllWeaponsAsync` 无 token）→ `BatchComputeAsync` 无 token | ❌ | 离开页面仍继续请求/写库存 |
| 深境螺旋·刷新 | `RefreshCommand` → `SpiralAbyssService.RefreshSpiralAbyssAsync(ctx, userAndUid)` → `GetPlayerInfoAsync`、`GetSpiralAbyssAsync`×2（均无 token） | ❌ 服务签名无 token | 不可取消，回写单例缓存集合 + 写库 |
| 幻想真境剧诗·刷新 | `RoleCombatService.RefreshRoleCombatAsync` 同上 | ❌ | 同上 |
| 幽境危战·刷新 | `HardChallengeService.RefreshHardChallengeAsync` 同上（含 `GetHardChallengePopularityAsync`） | ❌ | 同上 |
| 实时便笺·刷新 | `dailyNoteService.RefreshDailyNotesAsync()`（未传 token）；派生列 `CreateZenless/StarRailNoteEntriesAsync(..., CancellationToken.None)` | ⚠️ 方法有可选 token，调用方没给 / 硬编码 None | 不可取消；任务完成后仍会改 `ZenlessNoteEntries/StarRailNoteEntries` |
| 实时便笺·添加/修改/移除 | `AddDailyNoteAsync`（未传 token）；修改走 DB | ⚠️ 同上 | 不可取消 |
| 祈愿记录·刷新（WebCache/SToken/手动） | `GachaLogViewModel.PrivateRefreshAsync` → 各 QueryProvider（`GachaLogQuerySTokenProvider` 的 `GetZZZUserGameRolesAsync`/`GenerateAuthenticationKeyAsync` 无 token）→ `GachaLogService.Refresh*Async(..., CancellationToken)` | ⚠️ 主流程带 token，取令牌前两步没带 | 主流程可取消，前置步骤不可 |
| 签到卡片·全签 | `SignAllAsync` → `entry.SignAsync()` / `UpdateAsync()` 全都没传 token | ❌（方法有可选 token） | 不可取消；`Task.WhenAll` 无超时 |
| 旅人日记卡片 | `GetLedgerAsync(userAndUid, 0, CancellationToken.None)` | ❌ 硬编码 None | 不可取消 |
| 设置·检查更新 | `UpdateService.CheckUpdateAsync()` 未传 token（内部 `UpdateManifestClient` 自带超时 CTS） | ⚠️ | 有 8s/单源超时，尚可 |
| 登录·密码登录 | `HoyoPlayPassportClient.LoginByPasswordAsync` → **NotSupportedException** | — | **P0 崩溃** |
| 登录·扫码（国服） | `UserQRCodeDialog` → `CreateQrLoginAsync` / `QueryQrLoginStatusAsync`（`userManualCancellationTokenSource`） | ✅ 关闭对话框即取消 | 正常 |
| 登录·手机验证码 / 国际服 | 请求无 token（`Token` 可传但调用方没传） | ⚠️ | 可取消性弱 |
| 风控 1034·账号验证弹窗 | `GetActionTicketInfoAsync` / `VerifyActionTicketPartlyAsync` / `CreateEmailCaptchaByActionTicketAsync` → **NotSupportedException** | — | **P0 崩溃**（国服）；发送验证码成功后还有无 token 的 `Task.Delay(10s)` |
| 主页·游戏卡片启动 | `LaunchCommand` → 账号切换/`CreateAuthTicketAsync`（无 token） | ⚠️ 启动流程无需取消 | 可接受 |
| 主页·兑换码 | `RedeemAsync` → `GetSupportedRolesAsync` 等（无 token） | ⚠️ | 不可取消 |
| 角色/武器资料·培养计算、圣遗物/角色伤害相关 | `EnkaClient.SendAsync` 只释放 Response，不释放 Request | 有 token | ⚠️ 请求对象泄漏（量小） |
| 图片缓存加载（`CachedImage`） | `ImageCacheDownloadOperation.DownloadFileUsingHttpClientAsync` → `SendAsync(req, ResponseHeadersRead)` 无 token | ❌ | 快速滚动/离开页面时下载不取消 |
| 元数据同步（启动/Wiki） | `WikiMetadataSyncService.SyncAsync(false, CancellationToken.None)` 后台跑；单请求有 `CancelAfter` | ⚠️ | 整体运行不可取消 |

### 2.3 结构性缺陷

1. **超时**：`DefaultConfiguration / XRpc*Configuration` 全部 `client.Timeout = Timeout.InfiniteTimeSpan`（`ServiceCollectionExtension.HttpClient.cs:66,76,87,103,116,126,136`），`SocketsHttpHandler` 只改了 `UseProxy/AllowAutoRedirect`，`ConnectTimeout` 保持默认无限（只有 `GamePackageService` 设了 30s，`ServiceCollectionExtension.HttpClient.cs:55`）。也就是说：**一次 DNS 卡住/服务器不回包，又没有传 token 的按钮，请求就永远挂着**。
2. **重试/重定向**：
   - `RetryHttpHandler.SendAsync` 重试 3 次，靠 `HttpRequestMessage.Resurrect()` 反射重置私有字段 `_sendStatus` / `_bufferedContent` / `_disposed`（`HttpRequestMessageExtension.cs:16-28`）；.NET 升级改字段名就会静默失效（发两次请求抛 “already sent” 或 body 重读失败）。
   - `ServerDomainRedirectHandler.cs:38` 先 `response.Dispose()`，43 行又读 `response.StatusCode`（当前能读，但属于已释放对象访问）；46 行 `request.Content = null` 没有 Dispose 旧 content。
   - `RetryHttpHandler` 只处理 `HttpRequestException`，没有按 `Retry-After`/指数退避，4xx 不重试（合理），但 `CancellationToken` 触发的 `TaskCanceledException` 不会被误重试（OK）。
3. **静默失败**：`SafeForget` 捕获所有非取消异常只做 `SentrySdk.CaptureException`（`TaskExtension.cs:22-27`），而 `LoggerFactoryExtension.cs:21-23` 明确写了 DSN 默认空、不上报；同时 DI 只挂了 `AddDebug()`（`DependencyInjection.cs:29-35`）。所以后台刷新（便笺派生列、星铁列、卡池更新、启动更新检查等）失败时**用户和开发者都看不到任何记录**（只有少数地方手动 `WriteStartupErrorLog`，例如 `DailyNoteViewModel.cs:191-193`）。
4. **崩溃面**：任何 `[Command]` 方法抛出的非取消异常都会进 `ExceptionHandling.OnAppUnhandledException`（`ExceptionHandling.cs:53-107`）：写日志 → 标 `Exiting` → 弹 `ExceptionWindow`；`ExceptionWindow` 关闭时 `ProcessFactory.KillCurrent()`（12-20 03:13 日志里的 `KillCurrent` 就是这条）。多数命令没有 `try/catch`（`PrivateRefreshAsync`、三个战绩页 `RefreshAsync`、养成计划同步等只 catch 了 `OperationCanceledException`）。
5. **命令并发**：113 个 `[Command]` 全部没写 `AllowConcurrentExecutions`，即 CommunityToolkit 默认「执行中禁用重复触发」✅；但代码里还有一批 `SafeForget()` 的即发即忘刷新（81 处）没有互斥——例如 `GachaLogViewModel.UpdateStatisticsAsync` 被 3 个属性变更回调各自 `SafeForget`，切模式时会并发反复计算旧/新集合。

---

## 3. 其它体检发现（按严重度）

### P0 / 必现或高概率

1. **国服「密码登录」按钮 = 必崩**（已由 `startup-error.log` 12-20 03:13 `Application.UnhandledException … UserAccountPasswordDialog.PrivateLoginAsync line 71 → NotSupportedException` 实锤）。点「密码登录」填完提交 → 异常窗弹「应用程序遇到未处理的异常」→ 关窗进程被杀。建议：直接隐藏/禁用两个密码登录入口（`UserView.xaml` 的 `LoginByPasswordCommand` / `LoginByPasswordOverseaCommand`，国服后端没实现），或补上空实现并返回友好错误。
2. **国服账号验证弹窗 = 必崩**：`PassportClient` 的 `GetActionTicketInfoAsync` / `VerifyActionTicketPartlyAsync` / `CreateEmailCaptchaByActionTicketAsync` 全是 `FromException(NotSupportedException)`。只要某个接口回 `x-rpc-verify` 触发 `UserVerificationService`（`Service/User/UserVerificationService.cs:23-46`），点进弹窗就崩。建议同 1：入口隐藏或实现接口。
3. **假失败的“角色更新”**（§1）：`updated == 0` 与“没拉到角色”共用提示，误导用户以为更新失败。

### P1

4. 深境螺旋 / 幻想真境剧诗 / 幽境危战刷新接口没有 `CancellationToken`：离开页面后：请求继续 → 校验通过后写 SQLite（`SpiralAbyssRepository.Update…`）→ 在 UI 线程改单例里的 `ObservableCollection<XxxView>`（`SpiralAbyssService.cs:118-142`）。若页面缓存已卸载，这里还会触发已解绑页面/VM 的集合通知。
5. 无超时 + 无取消（§2.3-1）。
6. 后台失败静默（§2.3-3）。
7. 养成计划同步整条链路 `CancellationToken.None`（§1.3）。
8. 实时便笺派生列 `CancellationToken.None`（`DailyNoteViewModel.cs:180-181`）；且 `RefreshDerivedEntriesAsync` 在页面卸载后仍会 `ZenlessNoteEntries = …` 写回 VM 属性（SafeForget 兜底异常，但会继续跑）。
9. `LoginByThirdPartyOverseaCommand` 用 `ShowWebView2WindowAction.Show` 后 `await contentProvider.GetResultAsync()`：若用户在 WebView 关闭时取消，是否返回 `null`/如何回收 WebView 需单独验证（该路径依赖 WebView2 窗口生命周期）；国服客户端 `LoginByThirdPartyAsync` 也是 NotSupported 桩（若 UI 暴露了国服入口同样会崩）。
10. `SignInViewModelSlim.SignAllAsync` / `UpdateAsync` 不传 token，且循环内 `await entry.SignAsync()` 无取消；`UpdateAsync` 的 `Task.WhenAll` 里有任一抛异常（非业务失败）就会让整个命令进异常窗。

### P2

11. `EnkaClient.TryGetEnkaResponseAsync`（`Web/Enka/EnkaClient.cs:63`）：只 `using (HttpResponseMessage)`，`builder.HttpRequestMessage` 未释放（每请求一个 `HttpRequestMessage` + 内容）。建议改用 `builder.SendAsync` 或 `using (HttpRequestMessage req = builder.HttpRequestMessage)`。
12. `ImageCacheDownloadOperation.DownloadFileUsingHttpClientAsync`（`:115`）`SendAsync` 无 token：图片下载不能随页面/取消按钮中止。
13. `ServerDomainRedirectHandler` 在 `response.Dispose()` 后读 `response.StatusCode`；`request.Content = null` 未 Dispose。
14. `RetryHttpHandler` 的反射 `Resurrect()` 依赖 .NET 内部字段名（`_sendStatus`/`_bufferedContent`/`_disposed`）。
15. `GachaLogQuerySTokenProvider`（`:41,61`）不带 token；`LaunchExecutionGameIdentityHandler`（`:85`）`CreateAuthTicketAsync` 不带 token；`UserService`（`:95`）`GetCookieAccountInfoBySTokenAsync` 不带 token；`PromotionDeltaFactory`（`:32,38`）不带 token（这些最终都能取消入口，但当前都是“不可取消”）。
16. `startup-error.log` 把正常退出也当 `System.Exception` 记（`App.xaml.cs:73`、`MainWindow.OnWindowClosed`、`TryRestartElevated` 等），230KB 日志里绝大部分是噪声，排障时需要过滤。
17. `avatar_infos.RefreshTime` 列已 `[Obsolete]`，存量数据全是 `0001-01-01`（无害，但字段/迁移可清）。
18. `DailyNoteViewModel.CreateStarRailNoteEntriesAsync` 的取证日志 `StarRailRolesFetched` 每次刷新都写 `startup-error.log`（`DailyNoteViewModel.cs:281-283`），进一步放大噪声。
19. 命令普遍只捕获 `OperationCanceledException`（如 `PrivateRefreshAsync:1245`、三处战绩 `RefreshAsync` 的 `catch (OperationCanceledException)`）：其他异常会进全局异常窗，而不是 InfoBar 提示。
20. `HttpContentSerializer.DeserializeAsync` 在 `SendAsync` 内失败会返回 `default` 且发 InfoBar（`HttpRequestMessageBuilderExtension.cs:75-90`）；调用方如果只判 null 不判返回码，容易把「解析失败」当「空数据」——建议统一在 builder 层返回明确的失败标记（目前多数调用方还会走 `ResponseValidator`，影响有限）。
21. 未提交改动（Yae 5.6.1 修复 / `GitRepositoryService` URL DGP-Studio / `GachaEvent.json`）尚未发布：安装版 7.3.0.1 不含 12-19 的 Yae 修复，**「通过 Embedded Yae 同步」背包/养成在安装版上仍会失败**（等打新包）。构建产物需按 README 重新 build + ISCC（本次未动）。
22. 角色元的 `IsPlaceholder`（旅行者/奇偶）与 `SummaryAvatarFactory` 的 `Verify.Operation(ConstellationExtraLevels.TryCompute(...), "Constellation count mismatch")`：如果未来某新角色元数据命座数暂时少于 6，整页加载直接抛异常（建议降级为“按无加成显示”而不是 Verify 失败）。

---

## 4. 建议的修复顺序（最小改动 → 最大收益）

1. **修文案 + 三分支提示**（`CultivationViewModel.cs:956-958`）：区分「拉取失败 / 无变化 / 部分更新」，这在 10 行内，直接消除“角色更新失败”的误报。
2. **隐藏/禁用密码登录与国服账号验证入口**（`UserView.xaml` + `UserAccountVerificationDialog`），或把 `HoyoPlayPassportClient` / `PassportClient` 的 `NotSupportedException` 桩改成返回可校验的错误响应并显示 InfoBar，避免异常窗 + 杀进程。
3. **给三个战绩页服务补 `CancellationToken`**（接口 + 实现 + VM 传 `CancellationToken`），并把 `PrivateRefreshAsync` 等命令的 `catch` 从仅 `OperationCanceledException` 扩展到 `Exception` → InfoBar。
4. **全局 HTTP 超时**：给 XRpc 等客户端加 `ConnectTimeout = 10~30s` 与按请求的 `CancelAfter`（30~60s），并把养成/便笺/签到/旅人日记/计算器链路的 `None`/默认令牌改成 VM `CancellationToken`。
5. **日志**：`SafeForget` 在 Sentry 之外落一条本地 ring-buffer 日志；`startup-error.log` 只记真异常，正常退出改为普通 debug 行。
6. **发布**：把 12-19 的 Yae 修复 + 以上修复合入新版本（当前 `latest.json` 仍是 7.2.0.0，已安装的是未发布的 7.3.0.1）。

---

## 附：本次体检读取/核对的最小证据清单

- 安装版：`D:\Ellen.Launcher\Ellen.Launcher.exe` 版本 `7.3.0.1+8fb1763`；数据目录 `D:\Ellen.Launcher\ellendata`（settings.json 里 `Ellen::Application::DataFolderPath`）。
- DB：`avatar_infos`（Uid 113307013=98 条、105707925=83 条）、`cultivate_projects`（3 个，选中项目 9D38F3C5… 原神 33 条）、`cultivate_entry_level_informations`（33 条全部存在，From==当前）。
- 错误日志：`startup-error.log` 12-20 03:13 `UserAccountPasswordDialog.PrivateLoginAsync line 71 → NotSupportedException`，随后 `KillCurrent`。
- 元数据：`Resource/Metadata/Genshin/CHS/Avatar` 125 个角色；DB 里 105 个角色缺的只有旅行者（占位）与奇偶（占位），命座数与元数据 0 不一致。


---

## 5. 修复落地（22:1x，未提交、未打包）

已按 §4 的 1–4 项及部分 §3 项改完，`dotnet build -c Release -p:Platform=x64` **0 错误**（130 个既有 IDE0005 警告）。装出来的 7.3.0.1 安装包未重打，`latest.json` 未动。

| 项 | 改动 | 文件 |
| --- | --- | --- |
| 角色同步三分支提示 | `UpdateDbAvatarInfosAsync` 返回 `(Infos, Fetched)`；拉取失败静默返回（校验器已弹错）；`updated>0` → 已更新 X；`skipped>0` → 新增 `ViewModelCultivationSyncAvatarInfoNoChanges`“所有角色条目已是最新，无需更新”；否则仍报未获取到角色。原神 / 绝区零两条同步均改 | `Service/AvatarInfo/AvatarInfoRepositoryOperation.cs`、`AvatarInfoService.cs`、`ViewModel/Cultivation/CultivationViewModel.cs`、`SH.resx`、`SH.en.resx` |
| 同步链路可取消 | 养成计划原神 / 绝区零同步里所有 `CancellationToken.None` → VM `CancellationToken`；命令外包 `try/catch (OperationCanceledException)` 静默退出；`ToImmutableDictionary` / `ToFrozenDictionary` 对重复 Id 改为安全去重（不再抛 ArgumentException 崩） | 同上 |
| 国服账密登录 | 隐藏米游社登录里的「账密登录」按钮；`UserViewModel.LoginByPasswordAsync` catch `NotSupportedException` → 新增 `ViewModelUserPasswordLoginUnsupported` InfoBar（不再走全局异常窗） | `UI/Xaml/View/UserView.xaml`、`ViewModel/User/UserViewModel.cs`、resx |
| 国服账号验证 | `UserAccountVerificationDialog` 的 `TryValidateAsync` / `SendEmailCaptchaAsync` catch `NotSupportedException` → 新增 `ViewModelUserVerificationUnsupported` InfoBar 并返回，不再崩 | `UI/Xaml/View/Dialog/UserAccountVerificationDialog.xaml.cs`、resx |
| 三个战绩页刷新回收 | `ISpiralAbyssService/IRoleCombatService/IHardChallengeService.Refresh*Async` 增加 `CancellationToken token = default`；实现里 `GetPlayerInfoAsync/GetSpiralAbyssAsync/GetRoleCombatAsync/GetHardChallengeAsync` 全传 token；VM `RefreshCommand` 传 `CancellationToken` 并新增 `catch (Exception ex) { messenger.Send(InfoBarMessage.Error(ex)); }` | 接口与 3 个服务、3 个 ViewModel |
| 我的角色刷新异常 | `AvatarPropertyViewModel.PrivateRefreshAsync` 增加 `catch (Exception ex)` → log + `InfoBarMessage.Error` | `ViewModel/AvatarProperty/AvatarPropertyViewModel.cs` |
| 便笺刷新回收 | `RefreshCommand` 改 `RefreshDailyNotesAsync(CancellationToken)` 并 try/catch（OCE 静默、其他 InfoBar）；`RefreshDerivedEntriesAsync(token)` 不再硬编码 None，取消单独 catch；`AddDailyNoteAsync` 传 `CancellationToken`；集合变更事件传 VM token | `ViewModel/DailyNote/DailyNoteViewModel.cs` |
| 连接超时兜底 | 全局 `SocketsHttpHandler.ConnectTimeout = 15s`（客户端 `Timeout` 仍无限，由调用方令牌控制） | `Core/DependencyInjection/ServiceCollectionExtension.HttpClient.cs` |
| 请求释放 | `EnkaClient` 增加 `using (HttpRequestMessage request = builder.HttpRequestMessage)`；图片下载 `SendAsync/ReadAsStreamAsync/CopyToAsync` 全部传 token，取消时不再换源重试；`IImageCache.GetFileFromCacheAsync` / `IImageCacheDownloadOperation.DownloadFileAsync` 增可选 `CancellationToken`，`CachedImage` 传自身 token | `Web/Enka/EnkaClient.cs`、`Core/Caching/*`、`UI/Xaml/Control/Image/CachedImage.cs` |
| 后台失败留痕 | `SafeForget` 非取消异常除 Sentry 外写 `Bootstrap.WriteStartupErrorLog(ex, "SafeForget")` | `Core/Threading/TaskExtension.cs` |

**真机复测（新编译的 bin/Release 可执行文件，同一 `D://Ellen.Launcher//ellendata` 数据）**：养成计划 → 同步角色等级与天赋，进度框结束后右下角 InfoBar 由原来的「未获取到可用于同步的角色详情」变为 **「所有角色条目已是最新，无需更新」**，进程正常无异常窗；测试后已关闭。

### 第二轮继续（22:46–22:55）

- **卡片级卸载取消**：`ViewModelSlim` 增 `CancellationToken`（内部 CTS），`InitializeViewModelSlim` 在 `Unloaded` 时调 `CancelViewOperations()` 再标 `IsViewUnloaded=true`；签到卡片 `LoadAsync/RefreshEntriesAsync/SignAllAsync` 与旅人日记 `LoadAsync` 全部改传该令牌，并各自 catch `OperationCanceledException`（不再抛进 `AsyncRelayCommand` / 弹错误）。
- **抽卡前置步骤**：`IGachaLogQueryProvider.GetQueryAsync(game, token)`，三个提供器签名同步；`GachaLogQuerySTokenProvider` 的 `GetZZZUserGameRolesAsync` / `GenerateAuthenticationKeyAsync` 传 token；`GachaLogViewModel.PrivateRefreshAsync(optionKind, token)` 与 3 个刷新命令传 `CancellationToken`。
- **重定向处理器**：`ServerDomainRedirectHandler` 先取 `statusCode` 再 `response.Dispose()`；301/302/303 清空 body 时 Dispose 旧 `HttpContent`；重发前 `request.Resurrect()`。
- **日志分流**：新增 `Bootstrap.WriteStartupTrace(source, message)` → `startup-trace.log` 单行；`App.Exit / RedirectExit / ToastHelperMode / LightweightRedirectExit / PipeExit / ElevatedRestartExit / OnWindowClosed / KillCurrent / StarRailRolesFetched` 从 `startup-error.log` 挪到 trace；错误日志只留真异常与 `SafeForget`。
- **复测**：`dotnet build -c Release -p:Platform=x64` 0 错误；启动 bin/Release 版首页正常（签到卡/旅人日记卡/游戏卡均加载），关闭后 `startup-error.log` 大小未变（22:23 的 233,513B），新增 `startup-trace.log`（1466B，含 OnWindowClosed / App.Exit）。

**仍保留（未改）**：`RetryHttpHandler` 的 `Resurrect()` 反射私有字段（.NET 升级需回归）；`ServerDomainRedirectHandler` 是 HTTP 层面的 3xx 跟随（本 fork 关闭了自动重定向）；`GamePackageService` 下载链路的可选令牌。


---

## 6. 绝区零抽卡记录修复（23:0x，未提交、未打包）

### 6.1 两个问题的根因（实测）

- **每次只能获取 5 个**：游戏网页 authkey 接口 `public-operation-common/.../getGachaLog` 对绝区零**硬性每页只返回 5 条**（实测 `size=20` 无效，`page` 参数被忽略，只有 `end_id` 游标生效）；原神同一接口 20 条/页，所以观感差很多。旧实现还每页固定 sleep 1–2s，历史记录多时非常慢。
- **没有对应图片**：新版本刚上线时 Starward 物品元数据滞后（远端 `ZZZGachaInfo` 最高 54023、随包 10-21 快照缺 54024/1601 等）。实测拉取到新 S 级代理人 **1601「挽昼」**（已入库、有名字/品质），但 `GetById(1601)` 为 null → `Icon = UIIconNone`。官方头像 URL 是按 id 可预测的（`.../role_square_avatar/role_square_avatar_{id}.png`，200 可用）。

### 6.2 改动

- **切到米游社抽卡记录接口（20 条/页）**：`GET api-takumi-record.mihoyo.com/event/game_record_zzz/api/zzz/gacha_record?uid=&region=&gacha_type=&end_id=`，返回 `gacha_item_list` + `has_more`。
  - `ApiEndpoints.csv` 新增 `GameRecordZZZGachaRecord(uid, server, gachaType, endId)`（CN + 国际服域名）。
  - 新增 `Web/.../GameRecord/ZZZ/ZZZGachaRecord.cs`（`ZZZGachaRecordData` / `ZZZGachaRecordItem`，复用已有 `GameRecord.DateTime` 对象日期）。
  - `IZZZGameRecordClient` / `ZZZGameRecordClient` 新增 `GetZZZGachaRecordAsync`（与战绩接口同款 Cookie/FP + Gen2 X4 签名）。
  - `GachaLogService.FetchGachaLogsAsync`：绝区零优先走 `TryFetchZZZGachaLogsByGameRecordAsync`（用当前账号绑定的首个 ZZZ 角色 uid/region；6 个频段、`end_id` 游标 + `has_more`、S/A/B → 4/3/2 品质映射；20 条/页、页间与原神同款 1–2s 限速）；若未登录/未绑定角色/首条请求就失败则静默回退原 authkey 流程（手动输入老链接仍可用）。
- **图标兜底**：`ZZZGachaItemInfo` 新增 `IsAgentId` / `AgentIconUriFor` / `ResolveIconUri`：
  - 统计头像墙（`TrackZZZStatisticsItem`、`CreateZZZStatisticsItem`）、`ZZZSummaryItemConvertible`（每抽列表/汇总）、`BuildZZZHistoryWish` 的 UP 列表（元数据缺 1601 时用本卡池记录里的名字 + id 拼头像）全部走 `ResolveIconUri`。
  - 代理人为 1000–1999 段，缺元数据时直接拼官方头像；音擎/邦布图标 hash 无法推断，仍退回占位图（待 Starward 元数据更新后自动恢复）。

### 6.3 验证

- `dotnet build -c Release -p:Platform=x64` 0 错误。
- 启动 bin/Release 版 → 祈愿记录 → 绝区零：**独家频段顶部 1601「挽昼」已显示头像**（改前为占位）；点「刷新 → SToken」用新接口流程正常完成，无错误 InfoBar，`startup-error.log` 无新增（仍 22:23 的 233,513 B）。
- 另用 Python 直接复现发现：同样的 SToken 调旧 `getGachaLog` 每页固定 5 条（`size=20` 无效、`page` 被忽略、仅 `end_id` 翻页）；调新 `gacha_record` 每页 20 条且 `has_more`/`end_id` 正常（type 2/3 实测两页连续、1/5 正常、102/103 空）。


### 6.4 梦游布（54024）图标补齐（23:4x）

- **原因**：随包与 Starward 远端物品表最高只到 54023（艾瑞儿），54024 梦游布整条缺失；邦布图标是带 hash 的 `item_icon_*` 地址，无法按 id 拼出，所以上一轮的代理人 URL 兜底覆盖不到它。
- **图标来源**：米游社官方 WIKI 搜索接口 `act-api-takumi.mihoyo.com/common/blackboard/zzz_wiki/v1/search/content?keyword=梦游布&app_sn=zzz_wiki` 返回的 `icon`：`https://act-upload.mihoyo.com/nap-obc-indep/2026/11/24/141353238/c6f0d8aa1e9956d3cf4539c37792113a_232497017663695850.png`（512×512，与 54023 艾瑞儿的 WIKI 图标和 Starward 元数据图标**逐字节相同**，确认是同一张官方图标）。
- **改动**：
  - `Resource/Metadata/ZZZ/GachaItem.json` 追加 54024（名称 梦游布 / rarity 4 / type bangboo / 上述图标）。
  - `tools/ZZZGachaInfoGen/generate.py` 增加 `SUPPLEMENTS` 手工补充表，重新生成时不会丢，远程收录后自动以远程为准。
  - `ZZZGachaMetadataService.CreateState`：物品字典先用随包表打底、再用缓存/远程快照覆盖（远程有则让位、远程仍缺则用随包补充），所以旧缓存无需清也能立刻生效。
- **验证**：`dotnet build -c Release -p:Platform=x64` 0 错误；启动 bin/Release → 祈愿记录 → 绝区零 → 邦布频段：第一行「梦游布」已显示官方邦布图标（改前为占位）。`startup-error.log` 未变（仍 22:23 的 233,513 B），进程正常关闭。

## 7. 尚未修复（截至 23:45）

已全部在 `bin/Release` 里验证，但**安装版 `D://Ellen.Launcher`（7.3.0.1）仍是旧程序**，未提交、未重打安装包、`latest.json` 仍为 7.2.0.0，所以下列已修内容在安装版上都还看不到。

| 级别 | 未修项 | 说明 |
| --- | --- | --- |
| 发布 | 提交 + 重打安装包 + 更新 `latest.json` | 需明确指令；含 12-19 Yae 5.6.1 修复与本次全部修复 |
| P1 | 其余命令未统一兜底异常 | 已补 3 个战绩页 / 我的角色 / 便笺 / 签到 / 旅人日记 / 抽卡刷新；其余仍只 catch `OperationCanceledException` 的命令抛错会进全局异常窗，关窗即退出进程 |
| P1 | 全局异常窗仍会杀进程 | `ExceptionHandling` 逻辑未改，只是减少了触发源 |
| P2 | `RetryHttpHandler` 的 `Resurrect()` 依赖反射 `HttpRequestMessage` 私有字段 | .NET 升级需回归验证 |
| P2 | `GamePackageService` 下载链路部分 `GetStreamAsync` 无取消令牌 | 当前界面无入口 |
| P2 | 新音擎 / 新邦布图标自动兜底 | 仅手工补了 54024；音擎（12xxx/13xxx）和其他未收录邦布仍要等上游元数据或手工补充 |
| P2 | 国服账密登录 / 国服邮箱验证的真实实现 | 现只是隐藏入口 + 提示，`PassportClient` 内的桩仍在 |
| P3 | `startup-error.log` 旧内容未清 | 文件仍是 233,513 B 的历史记录，只是不再新增噪声 |


---

## 8. P1 修复（12-21 00:0x，未提交、未打包）

### 8.1 所有命令统一异常兜底
- 新增 `Core/Commands/CommandGuard.cs`：`Run/RunAsync`（无参/单参泛型），`OperationCanceledException` 静默；其余异常交 `ExceptionHandling.ReportCommandFailure`（写 `startup-error.log` 源为 `Command.{ViewModel}.{CommandName}` + Sentry + 右下角错误 InfoBar）。
- 源生成器 `SourceGeneration/Xaml/CommandGenerator.cs` 改生成包装调用：`new AsyncRelayCommand(() => CommandGuard.RunAsync(Method, "XCommand", this))` / 单参 `p => CommandGuard.RunAsync<T>(Method, p, ...)`，同步 `RelayCommand` 同理；覆盖全部 102 个 `[Command]`（含 ViewModel、页面、自定义控件、对话框）。
- 泛型参数用 `T?` 可空标注，编译无新增警告。

### 8.2 全局未处理界面异常不再杀进程
- `ExceptionHandling.OnAppUnhandledException`：保留日志与 Sentry；**数据库异常**（递归查 `DbException`）仍走原 `KillProcessOnDbExceptionNoThrow` 提示并退出；其余 UI 异常 `e.Handled = true`、不再设 `XamlApplicationLifetime.Exiting`、不弹 `ExceptionWindow`，改为右下角错误 InfoBar（同异常 3 秒内去重）。
- `ExceptionWindow.xaml.cs` 去掉 `Closed += KillCurrent`（窗口类保留但不再自动弹出）。
- 参数捕获 `IServiceProvider` 供非 UI 线程路径取 `IMessenger`。

### 8.3 验证
- `dotnet build -c Release -p:Platform=x64` 0 错误，生成的命令代码无新警告。
- 临时环境变量自测（已还原并重编译）：
  - `ELLEN_SELFTEST=command`：点「同步角色等级与天赋」→ 抛出 `InvalidOperationException`，右下角错误 InfoBar 正常显示堆栈，进程存活；`startup-error.log` 233,513 → 234,075 B。
  - `ELLEN_SELFTEST=unhandled`：UI 同步上下文抛出未处理异常 → 同样只弹 InfoBar，无异常窗、进程存活；日志增至 234,626 B（源 `Application.UnhandledException`）。
- 最终还原版冒烟：启动 → 养成计划 → 同步角色等级与天赋正常执行（进度框 → 完成），无异常日志新增。

### 8.4 §7 清单更新
- 已修：其余命令未统一兜底异常；全局异常窗仍会杀进程。
- 仍未修：提交/打包/`latest.json`；`RetryHttpHandler.Resurrect()` 反射；`GamePackageService` 令牌；新音擎/邦布图标手工补充；国服账密/邮箱验证实现；旧 `startup-error.log` 清理。


---

## 9. P2 / P3 修复（12-21 01:0x，未提交、未打包）

### 9.1 去掉 Resurrect 私有字段反射（P2）
- 新增 `Core/IO/Http/HttpRequestSnapshot.cs`：发送前抓取方法/URI/版本/请求头/请求选项/正文与内容头；每次重试或重定向用快照 `Create()` 出全新的 `HttpRequestMessage`，不再复位 `_sendStatus`/`_bufferedContent`/`_disposed`。
- `RetryHttpHandler`：3 次尝试各自新请求，5xx / 网络异常重试逻辑不变，SSL 错误仍切换备用域名；`response.RequestMessage` 指回原始请求后释放临时请求。
- `ServerDomainRedirectHandler`：每跳用快照新建请求（301/302/303 → GET 无正文；307/308 → 保留方法与正文），域名重写不变。
- `HttpRequestMessageBuilder`：发送前把正文与内容头缓存到 `CapturedContent*`；`Resurrect()` 改为 `RebuildHttpRequestMessage()` 重建全新请求（保留方法/URI/头/选项/缓存正文），供 SignIn / 战绩 1034 风控重试继续使用；删除 `HttpRequestMessageExtension.cs` 反射扩展。

### 9.2 下载链路令牌（P2）
- `PackageConverterContext` 增加 `Token`（默认 `None`；启动流程本身无用户级取消），`PackageConverterDeprecationContext` 构造加可选 `token`；`PackageConverter` 三处 `GetStreamAsync`、`ExtractToDirectoryAsync`、`StreamCopyWorker.CopyAsync` 全部传令牌。
- `BridgeShareContext` 增加 `Token`（默认 `None`），`BridgeShare` 分享图片下载传令牌。

### 9.3 新版本物品图标自动补齐（P2）
- `ZZZGachaMetadataService.FetchBannersAsync` 解析 HoYo.Gacha `Categories`（Character/Weapon/Bangboo 的 id、稀有度与 zh-cn 名称），对本地上游物品表缺漏的 id 并行向米游社官方 WIKI 搜索接口按精确同名取 `icon`（总预算 5s，最多 12 个，单条失败忽略），合并进快照并随 `GachaMetadata.json` 缓存。
- 刷新后实测新增 6 项带官方图标：54024 梦游布、54025「帕姆」、14160 蜃炎梦火、1651 卡芙卡、1661 知更鸟、1601 挽昼；快照 206 → 212 项。
- 仍无图标（官方 WIKI 尚无词条）：14165 蛛蜕遗歌、14166 星韵流彩、50001 伊埃斯、2011 哲、2021 铃；上游词条上线后每 12h 自动补。

### 9.4 国服账密登录真实实现（P2）
- 按米哈游通行证协议实测：`POST passport-api.mihoyo.com/account/ma-cn-passport/app/loginByPassword`，XRpc2 头（`x-rpc-app_id=bll8iq97cem8`、`client_type=2`、`game_biz=bbs_cn`、`x-rpc-device_id`、`x-rpc-device_fp`），正文仅 RSA 加密的 `account`/`password`，免 DS。
- `IPassportClient` / `PassportClient` 新增 `LoginByPasswordAsync(account, password, deviceFp, aigis, verify)`；`IUserFingerprintService` 新增 `GetAnonymousFingerprintAsync()`（复用 getFp 参数模板，登录前现场申请指纹）；`UserAccountPasswordDialog` 国服分支走 PassportClient，捕获 `X-Rpc-Aigis` 走极验、`X-Rpc-Verify` 时提示新设备短信验证暂不支持自动完成；`UserView.xaml` 恢复国服「账密登录」按钮，新增文案 `ViewModelUserPasswordLoginVerificationRequired`（中英文）。
- 验证（自测）：匿名指纹获取成功（`38d81ec9…`）；以假账号调用返回 `-3208 账号或密码错误`，说明请求头/加密/接口均生效（非签名/参数错误）。
- **未完成**：国服 `-3235` 新设备登录验证（短信验证码 + `checkRiskVerified`）与邮件/短信验证弹窗未实现，仍保留原 `PassportClient` 三个桩；遇到时给出明确提示，不再崩。

### 9.5 启动日志轮转与清理（P3）
- `Bootstrap.WriteStartupErrorLog` / `WriteStartupTrace` 增加体积轮转：`startup-error.log` ≥1MB → `startup-error.old.log`，`startup-trace.log` ≥2MB → `startup-trace.old.log`。
- 现有 234,626 B 历史 `startup-error.log` 已归档为 `startup-error.old.log`；冒烟启动后无新 `startup-error.log` 生成（无错误），仅 trace 正常追加。

### 9.6 验证
- `dotnet build -c Release -p:Platform=x64` 0 错误（自测代码已全部移除后重编译）。
- 启动自测（临时注入、已还原）：本地 HTTP 服务实测 `redirect=200`（302 跟随）、`flaky=200`（500×2 后重试成功）、POST 经 `Resurrect()` 重建后正文与新增头均保留；`EnsureInitializedAsync` 后 `GetById` 54024/14160/1651/54025 全部有图标；国服登录接口返回 `-3208`；随后正常启动冒烟 8s 存活、无错误日志。

**§7 仍未修更新**：发布（提交/打包/`latest.json`）、国服新设备短信验证流程、无 WIKI 词条的新物品图标、国服账号验证对话框对应桩。其余原 P1/P2/P3 项均已完成。


---

## 10. 国服新设备短信验证（12-21 01:2x，未提交、未打包）

- **协议**（据 UIGF-org/mihoyo-api-collect `password_hoyolab.md`）：国服密码登录返回 `retcode=-3235` 时响应头带 `x-rpc-verify`：
  `{ "action_ticket": 外层（用于换登录结果）, "verify_str": "{\"ticket\": 内层（用于短信验证）, \"verify_type\": \"2\"}" }`。
- **接口**（`ApiEndpoints.csv` 新增 3 条 CN 域名）：
  - `POST /account/ma-cn-verifier/verifier/createMobileCaptchaByActionTicket` `{action_ticket, action_type:"verify_for_component"}`（`-3101` 时响应头 `X-Rpc-Aigis` 触发极验）
  - `POST /account/ma-cn-verifier/verifier/verifyActionTicketPartly` `{action_ticket, action_type:"verify_for_component", verify_method:1, mobile_captcha}`
  - `POST /account/ma-cn-passport/app/checkRiskVerified` `{action_ticket}` → 返回 `LoginResult`
  - 三者统一 XRpc2 头 + `x-rpc-device_fp` + Gen2/PROD 签名（与国服 `createLoginCaptcha` 同款）。
- **实现**：
  - `IPassportClient` / `PassportClient`（CN）新增 `CreateMobileCaptchaByActionTicketAsync`、`VerifyMobileActionTicketAsync`、`CheckRiskVerifiedAsync`；`PassportClientOversea` 对应 `NotSupportedException`。
  - `UserAccountPasswordDialog.LoginChineseAsync`：`-3235` + `x-rpc-verify` → `TryParseChineseRiskHeader` 拆外层/内层 ticket → 弹出 `UserAccountVerificationDialog.TryValidateChineseAsync`（标题/提示切换为短信模式，复用验证码输入与发送按钮；发送走 `CreateMobileCaptchaByActionTicketAsync` 并处理极验；确认后 `VerifyMobileActionTicketAsync` → `CheckRiskVerifiedAsync` 直接返回 `LoginResult`）。取消/失败回退提示 `ViewModelUserPasswordLoginVerificationRequired`（文案同步更新）。
  - `UserAccountVerificationDialog.xaml` 标题改为 `{x:Bind TitleText}`；新增中英文资源 `ViewDialogUserAccountVerificationSmsTitle` / `SmsHint`。
- **验证**：`dotnet build -c Release -p:Platform=x64` 0 错误；临时自测调用三个接口（假 ticket + 匿名指纹）均返回结构化 `-3003`（与直接 HTTP 探测一致），无异常/无崩溃；自测代码已移除并重编译。
- **未能验证的部分**：没有会触发 `-3235` 的真实账号，无法验证短信下发与 `checkRiskVerified` 成功路径；如接口字段/签名与服务端实际不符，会在弹窗阶段报错并回退提示，不会崩溃。原 CN `GetActionTicketInfoAsync` / `VerifyActionTicketPartlyAsync` / `CreateEmailCaptchaByActionTicketAsync` 三个桩保留未动（新流程不走它们）。

## 11. 仍未修（截至 01:2x）

| 级别 | 项 | 说明 |
| --- | --- | --- |
| 发布 | 提交 + 重打安装包 + 更新 `latest.json` | 仍未执行（需明确指令）；安装版还是旧 7.3.0.1 |
| 待真机验证 | 国服 -3235 新设备短信验证成功路径 | 代码已按文档实现，缺真实触发账号验证 |
| P2 | 官方 WIKI 尚无词条的新物品图标 | 14165 蛛蜕遗歌、14166 星韵流彩、50001 伊埃斯、2011 哲、2021 铃；上游上线后自动补 |
| P2 | 国服 PassportClient 三个旧验证桩 | 新 SMS 流程不使用；保留以防其他路径调用 |


---

## 12. 收尾（12-21 01:1x，未提交、未打包）

### 12.1 国服 PassportClient 三个旧验证桩补齐

- `ApiEndpoints.csv` 填入 CN 域名（原先 CN 列为空，导致 `PassportClient` 只能抛 `NotSupportedException`）：
  - `AccountGetActionTicketInfo` → `https://passport-api.mihoyo.com/account/ma-cn-verifier/verifier/getActionTicketInfo`
  - `AccountCreateEmailCaptchaByActionTicket` → `https://passport-api.mihoyo.com/account/ma-cn-verifier/verifier/createEmailCaptchaByActionTicket`
  - `AccountVerifyActionTicketPartly` → `https://passport-api.mihoyo.com/account/ma-cn-verifier/verifier/verifyActionTicketPartly`
- `PassportClient`（CN）实现：`GetActionTicketInfoAsync`（实测该接口 **仅接受 GET**，POST 返回 405；`action_ticket`/`action_type` 走查询串）、`CreateEmailCaptchaByActionTicketAsync`（POST，支持 `x-rpc-aigis`）、`VerifyActionTicketPartlyAsync`（POST，`verify_method=2` + `email_captcha`）；统一 Gen2/PROD 签名。
- 验证（临时自测，已移除）：三者以假 ticket 调用均返回结构化 `-3003 请求失败，请返回重试`（与直接 HTTP 探测一致），无异常；说明地址、方法、签名、参数形态均被服务端接受。

### 12.2 音擎 14166「星韵流彩」图标补齐

- Starward 远端与随包物品表仍停在 54023 / 无 14165·14166。
- 官方 WIKI 搜索中该音擎词条标题为 **「星韵流转」**（id 2333，S 级防护音擎、关联知更鸟；官方 3.4 公告与卡池名为「星韵流彩」，为同一把音擎），图标 `https://act-upload.mihoyo.com/nap-obc-indep/2026/11/24/428571341/e8ea2d0d0da4e4056b9ac29dbe759581_4531353682250805541.png`。
- `GachaItem.json` 追加 14166（名称 星韵流彩 / rarity 4 / type wengine / 该图标）；`tools/ZZZGachaInfoGen/generate.py` 的 `SUPPLEMENTS` 同步追加；因 `CreateState` 以随包表打底，旧缓存无需清即可生效。
- 自测 `GetById(14166)` → 星韵流彩，icon=ok。
- **仍缺**：14165「蛛蜕遗歌」（WIKI 搜索无词条）、2011 哲 / 2021 铃 / 50001 伊埃斯（官方头像地址 404，且其中哲/铃/伊埃斯不是卡池可抽物品）；等官方 WIKI 收录后自动补齐逻辑会按精确同名补上（若 WIKI 标题与卡池名不一致则需再手工补一条）。

### 12.3 仍未修（最终）

| 级别 | 项 | 说明 |
| --- | --- | --- |
| 发布 | 提交 + 重打安装包 + 更新 `latest.json` | 按约定发布类动作需明确指令；安装版仍是旧 7.3.0.1 |
| 待真机验证 | 国服 -3235 新设备短信验证成功路径 | 缺真实触发账号 |
| P2 | 14165 蛛蜕遗歌 图标 | 官方 WIKI 暂无词条，待收录后自动补 |
| 低 | 2011 哲 / 2021 铃 / 50001 伊埃斯 图标 | 非卡池可抽物品，官方头像地址 404，仅元数据分类里存在 |


---

## 13. 7.3.0.1 发布与清理（12-21 02:0x）

- **发布**
  - 版本：`7.3.0.1`（csproj `7.3.0.1`、`installer.iss` `MyAppVersion 7.3.0.1`）
  - 安装包：`publish/Ellen.Launcher-7.3.0.1-Setup.exe`，249,247,461 字节，SHA256 `BAEE3100D7CAC34DABA297B0E5ECD3A8581CBCE8460FFFD61F6E0999DB7069E8`
  - 提交：`93380f8`（`release: 7.3.0.1（体检修复：角色同步/登录/异常兜底/请求回收/绝区零抽卡与图标）`），已推送 `main` / `master`，标签 `v7.3.0.1`
  - GitHub Release：<https://github.com/lihua123123/ellen.launcher/releases/tag/v7.3.0.1>（已设为 Latest，资产 `Ellen.Launcher-7.3.0.1-Setup.exe`，digest 与本地一致）
  - `latest.json` 已更新为 7.3.0.1（version / publishedAt / pageUrl / downloadUrl / sha256 / size / notes），远端 main 已生效
- **清理**
  - 代码：删除自测残留 using；清理改动文件里 30+ 处 IDE0005 无用 using；删除已废弃的 `ExceptionWindow.xaml(.cs)` 及 3 个本地化键（`ViewExceptionWindow*`）
  - 产物：删除 `.tmp/`、`.tools/`、根目录 `obj/`、`Installer/build-*.log`、主项目旧 `bin/obj` 后全量重编（0 错误，警告 130 → 110）；删除测试/领域/源生成子项目 `bin/obj`；删除 `publish/` 下 7.2.0.0 与 7.2.1.1 旧安装包，仅保留 7.3.0.1
  - 冒烟：清理后构建启动正常（窗口标题「艾莲 7.3.0.1」，无 `startup-error.log` 新增）


---

## 14. Embedded Yae 同步修复与 7.3.0.1 重发（12-21 02:3x）

- **现象**：成就导入报 `ArgumentNullException (Parameter 'fieldId')` at `YaeService.GetAchievementAsync`；同链路背包同步 / 养成计划库存同步共用同一特征配置读取，同样失效。
- **根因**：服务端 7.3 特征配置 `AchievementFieldId_7.3.0.json` 把 `methodRva.toInt32` 改名为 `toUInt16`（值仍是协议第 7 个 RVA 槽位，347430928 / 国际服 347495296）；客户端 `MethodRva.ToInt32` 是 `required`，反序列化抛 `JsonException` 被 `SendAsync` 吞掉返回 `Body=null`，随后 `ArgumentNullException.ThrowIfNull(fieldId)` 触发。
- **修复**：
  - `MethodRva` 全字段改为非 `required`；新增 `toUInt16` 并保留 `toInt32` 作为旧配置回退（`SlotToUInt16`）；`MethodRvaWrapper`/`NativeConfiguration`/`AchievementFieldId` 容错可空并提供 `IsValid`；`TargetNativeConfiguration.ToUInt16` 写入第 7 个 RVA 槽位（管道 `RequestRva` 补 `Flush`）。
  - `FeatureService`：手工缓存，失败/无效结果不缓存，写 `startup-trace.log`（`FeatureFetchFailed`）；`YaeService` 统一走 `GetFeatureAsync`，配置缺失时提示 `ServiceYaeFeatureUnavailable`（中英文新增），修复 `TryGetGameVersion` 失败时弹两次错误。
  - `AchievementParser`：字段读取改 `GetValueOrDefault`，自动识别回退失败时安全返回 null 不再抛 `InvalidOperationException`。
  - 清理：「同类型注入」仅剩成就 / 背包 / 养成三入口，均走同一修复链路；删除未使用的 `YaeService.GetPlayerStoreBytesAsync` 与整个 `Service/Yae/AvatarData`（旧头像解析，无引用）。
- **验证**（临时自测已移除并重编）：`GetAchievementFieldIdAsync("7.3.0")` 返回 id=11/status=6/cur=12/fin=8、store=28546/ach=23781、CN toU16=347430928、OS toU16=347495296；新旧/404 JSON 容错通过；合成 25 条成就包解析出 `80001/1/STATUS_FINISHED/1700000000`；清理后构建启动正常（窗口「艾莲 7.3.0.1」）。
- **重发**：7.3.0.1 重打 `publish/Ellen.Launcher-7.3.0.1-Setup.exe`，249,192,105 字节，SHA256 `CBE84E6FF036F93529C84E55A397C1F9011CF4B2A79EE58EC2A58B0EBCF4EA42`；替换 GitHub Release 资产并更新 `latest.json`。


---

## 15. Embedded Yae 账号与分辨率污染修复（12-21 14:0x）

### 15.1 根因

- **分辨率**：`GameProcessFactory.CreateForEmbeddedYae` 固定 `-screen-fullscreen 0 -screen-width 800 -screen-height 450`；Unity 把窗口设置写回 `HKCU\Software\miHoYo\原神` 的 `Screenmanager Resolution Width/Height`、`Is Fullscreen mode`、`UnitySelectMonitor` 等 PlayerPrefs；Yae 收到 SessionEnd 后 `gameProcess.Kill()` 强杀，不恢复这些值；普通启动 `GameLaunchService` 只传 `-screen-fullscreen 1` 不传宽高，直接沿用 800×450。
- **账号**：`EmbeddedYaeLaunchExecutionViewModel` 的 `GameAccount` 取 `LaunchSchemeFilteredGameAccountsView` 里按注册表当前账号检测出的账号（且 DB `game_accounts` 为空时为 null）；`LaunchExecutionGameIdentityHandler` 在 `UsingHoyolabAccount`（默认 false）下完全忽略 `Identity.UserAndUid`（启动器当前选中的账号），只用注册表当前账号，因此刚玩过账号2后做账号1的 Yae 同步仍登录账号2。

### 15.2 修复

- **账号**：`LaunchExecutionGameIdentityHandler.BeforeAsync` 优先使用 `Identity.UserAndUid`（启动器当前选中米游社账号）：先 `IGameRegistrySessionService.Capture(Genshin)` 再按 `selected.User.Mid` `TryApply` 写回该账号的注册表登录快照；无快照时调用原 `HandleHoyolabAccountAsync` 申请登录票据。`GameProcessFactory.CreateForEmbeddedYae` 不再受 `UsingHoyolabAccount`/`AreCommandLineArgumentsEnabled` 限制，存在 `LoginAuthTicket` 就追加 `login_auth_ticket=`。
- **分辨率/登录态恢复**：新增 `Service/Yae/YaeGameStateSnapshot.cs`，Yae 调用前快照目标区服注册表（`Software\miHoYo\原神` 或 `Genshin Impact`）的 `MIHOYOSDK`、`Screenmanager*`、`UnitySelectMonitor*` 值（含类型）；`YaeService` 三个入口 `using (YaeGameStateSnapshot.Capture(feature.IsOversea)) { InvokeAsync }`，调用返回或抛异常后恢复并删除游戏新增的显示键，防止污染用户原窗口设置与登录账号。
- **验证**（临时自测已移除并重编）：快照恢复模拟写入 800×450/fullscreen 0/假 SDK/新 `Screenmanager` 键 → Dispose 后原 2560×1440/fullscreen 1/SDK 全部逐字节恢复、新增键被删；当前用户解析为选中账号1（mid `0xn1hcp5do_mhy`，PreferredUid 113307013）；注册表与自测备份比对完全一致。
- **重发**：7.3.0.1 再次重打，249,233,657 字节，SHA256 `150B1A50064D1421A92959778A10FEBC24085D6BCC9652FB1650A9BC7AAD45E8`，替换 GitHub Release 资产并更新 `latest.json`/发布说明。


---

## 16. 养成计划同步达标条目被跳过修复（12-22 00:1x）

- **现象**：养成计划项目「2」中瓦列里 `10000137` 实际等级 90（账号 105707925 的 `avatar_infos` 已缓存 90/命座0/技能 30601=10、30602=8、30605=1），但「同步角色等级与天赋」后条目仍显示 `AvatarLevelFrom=60 → AvatarLevelTo=90`、旧材料 11 项不变。
- **根因**：同步用 `AvatarPromotionDelta` 把当前等级/天赋夹到目标（`min(actual,target)`）；实际已达到/超过全部计划目标时（瓦列里 90/90、A min(10,9)=9、E min(8,6)=6、Q 1/1），`CalculateWikiAvatarConsumption` 返回空消耗，原逻辑 `if (OverallConsume.IsEmpty) { skipped++; continue; }` 直接跳过，导致 `LevelInformation` 永不更新、旧材料不清除；其他仍有未达标技能的条目能更新，只有全部达标条目静默卡在旧值。
- **修复**：`CultivationViewModel` 空消耗时再判定 `IsAllTargetsReached(levelInformation)`（Avatar/A/E/Q 的 From 全部 >= To），达标则 `CopyLevelInformation` 写回 `levelInfo` + `SaveEntryLevelInformationAsync` + `ReplaceEntryItemsAsync(id, [], broadcast:false)` 清旧材料并计入 `updated`；未达标的空结果仍跳过避免元数据缺失时误清。`ICultivationService`/`CultivationService.ReplaceEntryItemsAsync` 增 `broadcast` 可选参数。`CultivateEntryView.ParseLevelTexts` 对 AvatarAndSkill 在 From==To 时显示 `Lv.{From}`（隐藏箭头）而不是整行隐藏。
- **验证**：`dotnet build -c Release -p:Platform=x64` 0 错误（用户运行中的启动器曾占用 bin，先临时输出目录验证，关闭后标准构建通过）。未在界面上实际点击验证（避免改用户当前计划数据）。
- **重发**：7.3.0.1 再次重打，249,186,354 字节，SHA256 `5EE1DD43705148BB9266BB1625BC122906057EE6A4236B1BB6DB8F7D34615F17`，替换 GitHub Release 资产并更新 `latest.json`/发布说明。
