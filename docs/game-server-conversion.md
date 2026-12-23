# 官服 / B服转换（启动游戏）与受影响功能清单

> 2026-12-24。本次只实现「启动前把客户端转换到目标服务器并启动游戏」；其余依赖渠道的功能仅列出，不在本轮范围。

## 已实现

- 首页「游戏启动」卡片重绘为两行横向条目（图标 + 名称/UID + 官服/B服 分段选择 + 启动按钮）；目标服务器持久化到 `Ellen::Game::Genshin::Server`、`Ellen::Game::ZZZ::Server`。
- 点击启动时先检查客户端渠道是否与目标一致；不一致才转换，一致则直接启动（`GameServerConversionService`）。
- **原神 官服 ↔ B服**：复用 HoyoPlay/Sophon 官方分支清单，对比并替换渠道差异文件、安装/清理渠道 SDK（`PCGameSDK.dll`、`sdk_pkg_version` 等），再更新 `config.ini` 的 `channel / sub_channel / cps / game_biz`；首次离开官服时快照原官服字段，切回时原样恢复。
- **绝区零 官服 ↔ B服**：B服 = 国服资源 + 渠道叠加层（`PCGameSDK.dll`、`sdk_pkg_version`、`BLPlatform64/`，共 72 个文件，约 195 MB 解压）。
  叠加包随启动器资源 `Resource/GameConvert/ZZZ/BilibiliOverlay-3.1.0.zip` 内置，清单 `BilibiliOverlay.json` 固定每个文件的大小/SHA-256 并校验 zip SHA-256；进入 B服时按清单叠加并改 `config.ini`（`channel=14, sub_channel=0, cps=zzz_bilibili_pc, uapc=...`），回官服时按清单删除叠加文件（含空目录）并恢复官服字段。
- 启动行为：
  - 目标官服：保持原有米游社账号逻辑（注册表登录快照 / `login_auth_ticket`）。
  - 目标 B服：跳过米游社账号快照与 `login_auth_ticket`（B服使用 B 站账号体系）；原神/绝区零均启动游戏本体（`YuanShen.exe` / `ZenlessZoneZero.exe`），绝区零由游戏加载 `PCGameSDK.dll` 后通过 IPC 自动拉起 `BLPlatform64\PCGamePlatform.exe` B站登录窗（直接启动 PCGamePlatform.exe 会因缺少 IPC 约 18 秒后静默退出，已踩坑）。
- 运行中检测：绝区零同时检查 `ZenlessZoneZero` 与 `PCGamePlatform` 进程；启动转换期间 `GameLaunchService` 先校验/转换再拉起游戏。
- 转换遮罩：实际需要转换时显示全窗口半透明遮罩 + 居中卡片（ProgressRing +「正在转换官服中」/「正在转换B服中」），转换完成（或失败）后先收起遮罩，再启动游戏；已就绪时不显示遮罩。绝区零转换放到后台线程执行，避免阻塞 UI。
- 顺带修复：`PackageConverter.ReplaceGameResource` 在 `FromDataFolderName == ToDataFolderName`（国服官服 ↔ B服都是 `YuanShen_Data`）时不再对同一路径 `DirectoryOperation.Move`，避免原神同区渠道转换必然抛「重命名 _Data 目录失败」。

## 涉及的功能清单（本轮未做，后续需按渠道分别适配）

| # | 功能 | 现状态与渠道影响 |
|---|---|---|
| 1 | 账号登录/切换（米游社 SToken、扫码、账密、Cookie、auth ticket） | 仅官服账号体系；B服用 B 站账号，登录态不在米游社注册表/SToken 中。 |
| 2 | 首页账号卡片（昵称、头像、米游社 UID、角色 UID） | 只展示米游社账号；B服账号无对应数据，本次 B服目标下详情文案改为「B服（在游戏内登录）」。 |
| 3 | 角色列表绑定 / 角色同步 | 米游社绑定接口只返回官服角色。 |
| 4 | 祈愿 / 调频记录获取（原神祈愿、绝区零调频、星铁跃迁） | 官服通过游戏 `webCaches` 或米游社/抽卡链接；B服客户端无对应官服缓存/接口，需另找 B 服账单或手动导入方案。 |
| 5 | 抽卡记录导入/导出（UIGF/UIAF/JSON、手动 URL） | 数据格式通用，但需标记账号所属渠道，避免官服/B服记录混在一起；B服导入来源待补。 |
| 6 | 实时便笺（原神树脂/洞天、星铁体力、绝区零电量/日程）及桌面通知 | 全部调用米游社 API，B服不支持。 |
| 7 | 签到与社区活动（米游社/HoYoLAB 签到、活动日历） | 同上，仅官服；B服无对应接口。 |
| 8 | 战绩查询：深境螺旋 / 幻想真境剧诗 / 幽境危战 / 绝区零式舆防卫战 | 来自米游社战绩接口，仅官服；B服无记录可拉。 |
| 9 | 我的角色 / 角色资料 / 练度面板 / 圣遗物评分 | 依赖战绩接口与角色同步，仅官服。 |
| 10 | 成就、背包、养成计划同步（Embedded Yae 注入） | 通过注入启动游戏读取存档，理论可读 B服客户端，但账号识别、注册表会话、启动器与 B服反作弊/登录窗共存、B服登录窗由游戏自身 `PCGameSDK.dll` 通过 IPC 拉起，Embedded Yae 注入需实测与 B服登录窗共存；养成计划数据源同理。 |
| 11 | 兑换码（原神/星铁/绝区零） | 米游社兑换接口仅官服，B服需 B 站渠道兑换。 |
| 12 | 游戏公告 / 活动公告 / 祈愿事件时间轴 | 公告接口按官服 `hk4e_cn`/`nap_cn` 拉取；B服公告来源不同。 |
| 13 | 游戏更新 / 资源校验 / 修复 / 预下载 | 仅官服 HoyoPlay/Sophon；B服客户端由 B 站启动器 / `PCGamePlatform.exe` 更新，启动器不接管。 |
| 14 | 游戏路径自动识别 | 目前从官网卸载表 + `config.ini` / Unity 日志识别官服安装；B服安装目录可能需要手动指定（手动路径仍可正常转换/启动）。 |
| 15 | 启动参数 / 注册表账号切换 / HDR / Island 注入 / 进阶启动 | 账号注册表切换与 `login_auth_ticket` 已对 B服跳过；Island/HDR/进阶启动在 B服客户端上的兼容性未验证。 |
| 16 | 游戏内通知 / Toast / 账号切换消息 | 基于米游社账号事件，B服账号不触发。 |
| 17 | 养成计算器 / 抽卡统计 / 伤害公式 / 图鉴 / Wiki 等本地功能 | 不依赖服务器，通用；但「从我的角色导入」等入口只对官服有数据。 |
| 18 | 多账号/多区服管理（含官服/B服账号选择） | 当前仅官服账号模型；B服账号需独立存储与选择器。 |
| 19 | 版本更新后的 B服渠道组件维护 | 绝区零 B服叠加层目前基于 3.1.0 渠道组件（沿用 ZZZSwitch 的跨版本复用策略，3.4.0 实测解压/校验通过）；每次大版本仍需复验 `PCGamePlatform`/SDK 与 `config.ini` 字段；原神渠道 SDK 由 HoyoPlay 实时清单提供，无需随包更新。 |
| 20 | 安装包发布 / 更新清单 | 已随 7.3.0.2 出包并发布（`latest.json` 更新为 7.3.0.2，安装包 332,882,660 字节 / +79.8 MiB，主要来自随包 `Resource/GameConvert/ZZZ/BilibiliOverlay-3.1.0.zip` 78.6 MiB）。 |

## 验证记录（本地）

- 独立纯逻辑测试（链接生产源码 `GameChannelConfig.cs` / `ZzzBilibiliChannelConverter.cs`）：16/16 PASS —— 绝区零官服→B服（72 文件叠加、config 切换、保留无关键）、B服→官服（叠加文件与空目录清理、config 恢复、快照还原自定义官方字段）、原神官服/B服 config 字段写入与恢复。
- 解压/校验：72 个文件逐条 SHA-256 通过，`BLPlatform64` 70 个文件 + `PCGameSDK.dll` + `sdk_pkg_version`。
- 未做真实游戏目录转换实测（测试时本机原神正在运行，且转换会改动大体积游戏文件）；UI 截图/点击验证待运行环境空闲后补做。
