# Tasks：三个验收问题修复

## 问题 1：便笺页弹出「文档」文件夹
- [x] T1.1 新增 `Core/LifeCycle/InterProcess/ToastHelperMarker.cs`（Mark/Clear/IsPending，15s 新鲜度）
- [x] T1.2 `ToastNotificationService.LaunchToastHelper`：写标记 → 管道 → `explorer.exe "<exePath>"` 单参数 → finally 清标记；移除 `--toast-helper` 参数
- [x] T1.3 `Bootstrap`：args 探测改为 `ToastHelperMarker.IsPending()`；`TryHandleToastNotificationHelper` 结束后 Clear；删除 `ToastHelperArgument` 常量
- [x] T1.4 构建通过（Release 0 错误）；提权运行验证待用户验收（不弹资源管理器、toast 正常）

## 问题 2：养成计划切回卡顿
- [x] T2.1 复核重入路径：CultivationPage.xaml:583 挂 `InvokeCommandOnLoadedBehavior LoadCommand`；缓存页返回时重跑 LoadOverrideAsync → Projects 重查 DB → MoveCurrentTo 级联 UpdateEntryCollectionAsync 整表重建 + 统计标脏重建
- [x] T2.2 实现方案 A：`ViewModel.SkipLoadWhenInitialized` 虚属性（默认 false，Wiki SwitchSource 不受影响），CultivationViewModel 覆写 true
- [x] T2.3 构建通过；操作路径复测待用户验收

## 问题 3：旅行者置底
- [x] T3.1 `AvatarView.IsTraveler`（PlayerBoy/PlayerGirl）
- [x] T3.2 SummaryFactory 默认顺序 IsTraveler 首键分区 + 显式排序数组首位 `TravelerLast`（Default 保持空数组，避免单 bool 键不稳定排序打乱其余角色）
- [x] T3.3 构建验证通过；ZZZ 排序不变待用户验收

## 收尾
- [x] T4.1 三个问题分批提交（d3378a2 / 580c2e3 / e6d8aac），交用户验收
