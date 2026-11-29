# Spec：三个验收问题修复（便笺弹文档夹 / 养成页切回卡顿 / 旅行者置底）

日期：2026-11-28
范围：ellen-launcher（d:\EllenDB\ellen-launcher），不涉及安装器与出包流程。

## 问题 1：首次点开实时便笺时弹出「文档」文件夹

### 根因（已定位）
提权运行时，`Service/Notification/ToastNotificationService.cs` 的 `LaunchToastHelper` 执行：

```
explorer.exe "<exePath>" --toast-helper
```

Explorer 把第二个参数 `--toast-helper` 当作要打开的第二个位置；无效路径回退打开「文档」文件夹。
触发链：首次打开实时便笺页 → 强制联网刷新 → `DailyNoteNotificationOperation.SendAsync` 通知条件命中 → `ToastNotificationService.Show` → 提权分支 → explorer 拉起 → Explorer 窗口弹出。

### 修复方案
保持「经 explorer.exe 降权」的既有设计，只改模式传递方式：explorer 命令行只带 exe 路径这一个参数，helper 模式改用标记文件传递。

- `ToastNotificationService.LaunchToastHelper`：
  1. 先写标记文件 `%TEMP%\EllenLauncher.ToastHelper.flag`（内容为写入时刻的 `Environment.TickCount64`，覆盖写）；
  2. 创建管道服务器；
  3. `explorer.exe "<exePath>"`（单参数）拉起；
  4. `TrySendRequest` 结束后删除标记文件（finally）。
- 新增 `Core/LifeCycle/InterProcess/ToastHelperMarker.cs`（静态类）：
  - `bool IsPending()`：文件存在且 `TickCount64 - 文件内容 < 15_000` 视为有效（防陈旧标记误触发）；
  - `void Mark()` / `void Clear()`。
- `Bootstrap.MainCore`：把 `Array.IndexOf(args, ToastHelperArgument) >= 0 && TryHandleToastNotificationHelper()` 改为 `ToastHelperMarker.IsPending() && TryHandleToastNotificationHelper()`；`TryHandleToastNotificationHelper` 内在取到请求或失败后 `ToastHelperMarker.Clear()`。
- 删除 `Bootstrap.ToastHelperArgument` 常量（确认唯一使用点即上述行）。
- 管道超时 `Connect(100)`、服务器 `WaitForConnection` 5s 均不改（与原时序一致）。

### 失败模式
- 标记陈旧（崩溃残留）：15s 新鲜度判断 + 误触发时 `TryHandleToastNotificationHelper` 返回 false → 照常完整启动。
- 非 elev 进程从不写标记 → 普通实例只多一次 ≤1ms 的文件存在性检查。

## 问题 2：养成计划「材料统计 → 切走 → 切回 → 点养成物品」卡顿

### 排查结论（待实现中复核）
CultivationPage / BackpackPage 均为 `NavigationCacheMode="Required"` + `PreserveOnUnload=true` 缓存页。
高度怀疑：缓存页返回时 `Loading` 重入，若 XAML 挂有 `InvokeCommandOnLoadedBehavior Command="{Binding LoadCommand}"`（DailyNotePage 即如此），会带着仍存活的旧 ViewModel 重跑一次重量级刷新（重查数据库 + 重建集合），与列表容器再现实叠加造成卡顿。

### 修复方案（按复核结果二选一）
- **方案 A（若确认是 LoadCommand 重跑）**：在 CultivationPage/相关卡片的 `InvokeCommandOnLoadedBehavior` 处保证只在首次加载执行——优先在 ViewModel 层加守卫（如 `LoadCommand` 内检测已完成且数据仍在则直接返回），XAML 不动。
- **方案 B（若是列表容器再现实成本）**：对养成物品列表容器补 `CacheLength`（与 P3 对 Wiki 列表的做法一致）。

实现前先用 StartupProbe 埋点复现一次（`ELLEN_DISABLE_SINGLE_INSTANCE=1` 人工操作路径），拿到量化前后对比；若两种因素都在，A 为主 B 为辅。

## 问题 3：角色资料里 14 个旅行者排到列表最下面

### 数据事实
- 旅行者 = `AvatarIds.PlayerBoy (10000005)` / `PlayerGirl (10000007)`（d:\EllenDB\ellen-launcher\src\Ellen.Launcher\Ellen.Launcher\Model\Metadata\Avatar\AvatarIds.cs）。
- 14 个条目来自米游社战绩按元素返回的 7 元素 × 空/荧，`AvatarView.Id` 相同、`Element` 不同。
- 排序由 `AvatarPropertyViewModel.PrivateSortAvatars` → `AvatarPropertySortDescriptions.Get(kind)` 输出的 `SortDescription`（CommunityToolkit `AdvancedCollectionView`，按属性名反射取值）驱动。

### 修复方案
- `ViewModel/AvatarProperty/AvatarView.cs` 新增计算属性：
  ```csharp
  public bool IsTraveler => Id == AvatarIds.PlayerBoy || Id == AvatarIds.PlayerGirl;
  ```
  （`using Ellen.Launcher.Model.Metadata.Avatar;`）
- `AvatarPropertySortDescriptions.cs`：新增 `private static readonly SortDescription TravelerLast = new(nameof(AvatarView.IsTraveler), SortDirection.Ascending);`，插入**所有原神排序数组**的首位（Default 之外的 9 个数组：LevelNumber/Quality/ActivatedConstellationCount/FetterLevel/MaxHp/CurAttack/CurDefense/ElementMastery + Default 也加，保证默认排序同样置底）。`Ascending` 使 false（非旅行者）在前、true 在后。
- `ElementMasterySortDescriptions` 被 ZZZ 的 `ZZZElementMastery` 共用：ZZZ 代理人 `IsTraveler` 恒为 false，首位键不改变 ZZZ 现有顺序，可共用，不另拆数组。
- ZZZ 专用数组（`ZZZRankSortDescriptions`）不加，保持 ZZZ 行为逐字节不变。
- 只钉 `PlayerBoy/PlayerGirl`；`MannequinBoy/Girl` 不在用户诉求内，不动。

## 验证
1. 构建：Release 配置 `dotnet build` 通过（沿用既有构建命令）。
2. 问题 1：提权运行 → 添加便笺 → 打开实时便笺页触发通知 → 确认不再弹出资源管理器窗口；toast 仍正常显示（降权 helper 正常出 toast）。
3. 问题 2：材料统计 → 切走 → 切回 → 点养成物品，操作流畅；StartupProbe 输出中该路径无 >200ms 主线程阻塞块。
4. 问题 3：角色资料页任意排序模式下，14 个旅行者条目全部位于列表末尾，其余角色顺序相对关系不变；绝区零模式排序不变。

## 交付
- 三个问题各自独立提交（中文 `type:` 风格），修复完成后交用户验收；验收通过后按需出包。
