# 神医助手 Lite

![logo](StrmAssistant/Properties/thumb.png "logo")

基于社区版 StrmAssistant 的精简分支，由 StrmAssistantPlus 4.0.1.11 裁剪而来，只面向 Emby 4.11.0.28 及以上版本。定位是「小而美」：保留核心增强链路，砍掉维护成本高、误伤风险大的支线。

[English](README.en.md)

## 文档

- **更新日志**：[CHANGELOG.md](CHANGELOG.md)
- **贡献指南**：[CONTRIBUTING.md](CONTRIBUTING.md)
- **对外接口（评分 / ProviderIds）**：[API.md](API.md)
- **配置迁移**：[MIGRATIONS.md](MIGRATIONS.md)
- **安装与使用说明**：[Wiki](https://github.com/sjtuross/StrmAssistant/wiki)

## 版本信息

| 项目 | 说明 |
|---|---|
| 插件版本 | **1.0.0.9** |
| 最低 Emby 版本 | **4.11.0.28**（低于此版本拒绝加载） |
| 目标框架 | .NET 6.0 |
| 架构 | x64（实机验证）/ ARM64（NAS 基础部署通过） |
| 程序集名 | `StrmAssistantLite` |
| 配置前缀 | `StrmAssistantLite*.json` |

> 与 StrmAssistantPlus 使用不同的 PluginId、程序集名与配置文件名，同机可并存且互不覆盖；中文搜索的索引标记前缀也改成了 `StrmAssistantLite_`，不会与 Plus 的索引互相污染。

## 与 StrmAssistantPlus 的差异

Lite 在 Plus 4.0.1.11 基础上移除了以下支线，配置项、计划任务与前端入口一并删除：

- **图像捕获**：截图、预览缩略图、背景图与「独占提取模式」（接管 Emby 原生 ffprobe 与截图）。
- **元数据缓存**：`override/` + `cache/` 双层缓存、有效期与过期清理任务。
- **深度删除**：删除条目时连带删除 strm / 符号链接背后的文件，以及删除通知接管。
- **片源体检**：文件名宣称与实际媒体信息交叉比对的体检报告。
- **配置导入导出与常用任务快捷入口**：设置页不再提供这两处重复入口。
- **低版本兼容分层**：不再保留 4.9 / 4.10 适配路径，只维护 4.11.0.28 单一基线。

## 本版本变更（1.0.0.9）

📝 文档与构建

- 构建脚本新增 `-p:StrmAssistantDeploy=false`：显式关闭本地构建自动部署到 Emby 插件目录（此前 `-p:StrmAssistantPluginOutputDir=` 传空仍会落到默认实机目录）
- 文档补齐：README / README.en 增加「片头片尾」功能与设置页（共 6 个 Tab）、补「刮削片头片尾标记」任务；MIGRATIONS 登记片头片尾配置与默认源顺序归一；CONTRIBUTING 修正构建命令并补充计划任务命名约定

## 功能特性

### 起播与媒体信息

- **预提取媒体信息**：入库前后自动探测，播放时无需等待 ffprobe，显著提升起播速度
- **ISO 与碟片目录**：原始 ISO 与未封装的 BDMV / VIDEO_TS 目录都按碟内正片采样，解析 MPLS 播放列表的语言与章节；Linux/Docker 进程内 UDF 读取，无需挂载或 libudfread
- **信息持久化**：探测结果落盘为 `*-mediainfo.json`，支持导出、恢复与清理后重新提取
- **HDR 标注**：识别 CUVA 动态元数据并显示为 `HDR Vivid`，双层杜比视界标注 Profile 7，可选写入 MaxCLL / MaxFALL 与 mastering display
- **排除规则**：按路径关键词、容器后缀跳过提取
- **自动补漏**：扫库后自动补齐缺失项，失败条目记入重试队列（默认上限 3 次）
- **按需提取**：打开详情页缺流时入队，播放时预取下一集
- **音乐元数据快照**：默认关闭，开启后歌曲名、专辑、艺术家、流派与主图可随 JSON 备份恢复
- **外部工具**：可自定义 ffprobe / ffmpeg 路径，支持 rffmpeg 分布式提取
- **条目操作**：条目与媒体库右键菜单可批量提取 / 清除媒体信息、清除章节图

### 多版本

- **自动合并**：电影默认按目录合并，剧集默认按媒体库合并；仅全局范围支持跨库合并，不强制官方命名规范
- **展示增强**：标签显示画质档位、视频编码、码率与体积（如 `4K HEVC 46.1Mbps 168.4MB`）
- **服务端标签**：同一标签写入 `MediaSourceInfo.Name`，Kodi、Apple TV 与手机 App 均可见
- **排序与拆分**：按画质、体积、路径排序；删除整季某版本前可预览会删掉哪些文件

### 元数据增强

- **中文元数据**：自定义 TMDb / TVDB 备选语言与回退顺序，可阻断非备选语言简介、繁体优先、新建库默认 TMDb
- **社区评分**：TMDb / IMDb 二选一统一写入 `CommunityRating`，支持最少票数门槛与无分时清除；豆瓣评分不参与社区评分，只用于徽章与 ProviderIds 输出
- **豆瓣**：评分徽章、Kodi ProviderIds 输出、简介与类型、演员中文名、海报兜底独立勾选；按需刷新带冷却，季级匹配带标题校验与映射缓存
- **ProviderIds 多评分输出**：豆瓣、MdbList 的 IMDb / Metacritic / Trakt / 烂番茄 / Letterboxd 等评分写入 `ProviderIds`，供 Kodi 皮肤、皮肤助手或第三方工具读取；不修改社区评分。未填写 MdbList API Key 时相关开关保持可见但不可用。详见 [API.md](API.md) 与下方「ProviderIds 多评分输出与读取」
- **剧集组刮削**：支持 TMDb 剧集组、本地剧集组 JSON 与季简介扩展信息
- **刮削优化**：按季获取单集元数据、跳过逐集兜底、跳过集图片请求
- **人物增强**：导入季演职人员、刷新人物信息
- **海报与排序**：原语言海报优先、拼音首字母排序、NFO 增强导入、清除标语
- **单集刷新**：按刷新范围、回溯天数与媒体库范围刷新，可挂触发器或由追更模式触发

#### ProviderIds 多评分输出与读取

`ProviderIds` 是 Emby 条目上的通用键值对，不是 Kodi 专用字段。插件把评分写入这里后，Kodi 皮肤、皮肤助手、第三方工具或自定义脚本都可以通过 Emby API 读取。默认写入 **IMDb、Metacritic、Trakt**，其余来源可在设置里勾选。

| 来源 | ProviderIds | Kodi 类型 | 说明 |
|---|---|---|---|
| 豆瓣 | `DoubanRating` | `douban` | 已有 |
| IMDb | `ImdbRating` | `imdb` | 与社区评分快照共用 |
| Metacritic | `MetacriticRating` | `metacritic` | 0–100 → /10 |
| Metacritic 用户 | `MetacriticUserRating` | `metacriticuser` | 0–100 → /10 |
| 烂番茄影评人 | `TomatoesRating` | `tomatometerallcritics` | 与 `CriticRating` 同源 |
| 烂番茄观众 | `PopcornRating` | `tomatometerallaudience` | 0–100 → /10 |
| Trakt | `TraktRating` | `trakt` | 0–100 → /10 |
| Letterboxd | `LetterboxdRating` | `letterboxd` | 用 `score/10` |
| RogerEbert | `RogerEbertRating` | `rogerebert` | `score` 为空时跳过 |
| MyAnimeList | `MyAnimeListRating` | `myanimelist` | 无分跳过 |

读取方式：

- **Kodi + E4K fork**：`core/common.py:get_Ratings()` 把 ProviderIds 映射成 Kodi `rating` 表；皮肤用 `ListItem.Rating(metacritic)` 等读取。官方 E4K 只认 `default` 与 `tomatometerallcritics`，不认这些辅助键。
- **Kodi + 皮肤助手**：助手调 `GET /StrmAssistant/Ratings?Ids=...`（或 `Keys=tt...`）或 Emby 的 `Fields=ProviderIds`，写 `Window.Property(...)`，详情页显示。
- **其他软件/脚本**：直接读 `GET /Users/{uid}/Items/{id}?Fields=ProviderIds`，或用聚合接口 `/StrmAssistant/Ratings`。

Kodi 限制：

- Kodi 22 的库列表 / 卡片只带默认评分，非默认 `Rating(douban)` / `Rating(metacritic)` 等恒空；详情页也只在它是默认评分时可读。Kodi 23 起才在列表 / 小组件填充类型评分。
- Kodi 会丢弃 0 和 >10 的评分，因此 RT / Metacritic 的百分比必须先除以 10。
- E4K 不写票数，`ListItem.Votes(...)` 为空。

### 界面与排序

- **条目显示**：详情页媒体信息、搜索结果媒体信息、隐藏无图人物、缺集美化与 TMDb 缺集、总集数显示、按季生成合集
- **媒体库与排序**：库卡片条目数、阻止合集库自动创建、自然排序、强制库顺序与用户偏好范围
- **搜索与日志**：屏蔽搜索页推荐区块、服务器日志倒序

### 片头片尾

- **STRM 检测**：让 Emby 原生片头 / 片尾检测处理 `.strm` 条目（默认开启，检测与调度仍走 Emby 原生任务）
- **在线刮削**：从 TheOtherDB（TODB）/ IntroDB / TheIntroDB 补齐缺失的片头片尾标记（`#DB`），按 TMDb / IMDb / TVDB 定位；默认顺序 `IntroDb,Todb,Tidb`（电影始终先查 TheIntroDB），第一个同时提供片头与片尾的源整条采用；TODB 支持可选播放密钥
- **播放跳过**：按标记自动跳过片头片尾并写入 `#SA`；刷新元数据后自动恢复原有标记
- **清除标记**：设置页「清除片头片尾标记」或条目右键清除

### 播放与安全

- **音轨字幕语言规范化**：修正外挂音轨 / 字幕的 `und` 标签，让 Emby 自带的简繁偏好真正生效（含「规范音轨字幕语言」任务）
- **演练模式**：破坏性操作只记录不执行，用于上线前验证

### 搜索与网络

- **中文搜索增强**：SQLite FTS5 + libsimple 分词器，支持中文模糊搜索、拼音搜索与繁简混检；可选纯数字按 TMDb ID 检索、排除原名
- **代理与直链**：HTTP 代理（全局 / 仅刮削白名单）、本地服务发现、STRM 与 LiveTV 直链重定向、客户端黑名单
- **TMDb 替换**：可替换 TMDb API / 图片地址与 Key

### 插件更新

- 固定检查本仓库 Release，发现新版本时自动下载、校验并替换插件 DLL（只保留一份旧版备份），重启 Emby 后生效；新版本要求更高的 Emby 版本时只通知。默认每周触发一次

## 设置页结构

插件设置分为 6 个 Tab，顶部提供**插件总开关**（关闭后不加载补丁、不订阅事件、不初始化队列，修改后需重启服务器）：

| Tab | 主要内容 |
|---|---|
| 基础设置 | 运行概览状态条、品牌与版本、插件总开关、追更模式与任务并发、中文搜索、内存管理、诊断与维护（含关于） |
| 高级功能 | 多版本（合并 / 展示）、播放与清理、安全（演练模式）、界面显示、媒体库与排序、搜索与日志 |
| 媒体信息 | 提取范围、提取策略（自动补漏 / 按需提取）、信息持久化、ISO 与 HDR |
| 元数据 | 中文元数据、社区评分、豆瓣、海报与人物、剧集刮削与分组、单集元数据刷新 |
| 片头片尾 | 片头与片尾检测（STRM 解锁）、在线刮削（TheOtherDB / IntroDB / TheIntroDB）、播放探测、清除标记 |
| 网络与接口 | 网络与直链、TMDb 接口 |

## 定时任务

| 任务 | 说明 |
|---|---|
| 提取媒体信息 | 批量探测媒体信息（不含截图） |
| 导出媒体信息 | 为已有媒体信息的条目导出或刷新 JSON，不重新探测或复制媒体文件 |
| 恢复媒体信息 | 从 JSON 备份还原媒体信息 |
| 合并多版本 | 扫描并合并同片多版本 |
| 同步评分数据 | 全库同步豆瓣 ID、缓存、徽章 / ProviderIds 评分、简介、演员、海报、影评人评分 |
| 统一社区评分 | 按所选来源全库对齐 `CommunityRating` |
| 刷新单集元数据 | 按范围与回溯天数刷新单集 |
| 刷新人物信息 | 刷新人物元数据与图片 |
| 刮削片头片尾标记 | 从 TheOtherDB / IntroDB / TheIntroDB 补齐缺失的片头片尾标记 |
| 规范音轨字幕语言 | 修正外挂音轨 / 字幕的 `und` 语言标签 |
| 检查插件更新 | 每周检查本仓库 Release，自动下载校验并替换插件（保留一份旧版备份），重启后生效 |

扫库后自动执行的后置任务：`自动补提取媒体信息`、`扫库后填充豆瓣 ID`。

## 安装

1. 从 Releases 下载 `StrmAssistantLite_v<版本>.dll`，重命名为 `StrmAssistantLite.dll` 后放入 Emby 的 `config/plugins` 目录
2. 重启 Emby
3. 在插件页确认版本并配置设置（首次保存后生成 `StrmAssistantLite*.json`）

安装与详细使用说明请查看 [Wiki](https://github.com/sjtuross/StrmAssistant/wiki)。

## 兼容性说明

插件采用动态适配机制：启动时检测 Emby 版本，优先使用 Harmony 补丁，不可用时回退反射，再回退公共 API。

| Emby 版本 | 兼容状态 | 备注 |
|---|---|---|
| 4.11.0.28 及以上 | ✅ 目标基线 | 中文/拼音/繁体/TMDb ID/IMDb ID 搜索、直链、ISO 与碟片目录、多版本、豆瓣全链路实测通过 |
| 低于 4.11.0.28 | ❌ 不支持 | 插件加载时直接拒绝，不加载任何补丁与功能 |

| 架构 | 兼容状态 | 备注 |
|---|---|---|
| x86-64 / x64 | ✅ 实机验证 | 4.11.0.28 |
| ARM64 / aarch64 | 🟡 基础部署通过 | 模块初始化、Health、ffprobe 自检通过；完整功能一致性未验证 |

### 能力边界

- **替代实现**：批量 DTO 改走模型 setter；局域网发现改走序列化 hook；章节保存按标记类型限定清理。
- **受限**：不再接管 Emby 原生截图与缩略图；不再提供全局 `SaveChapters` 保护 hook。
- **不提供**：深度删除、片源体检、元数据缓存。

> ISO / 碟片提取：Emby 的第三方 `IsoMounter` 插件与 4.11 不兼容，会阻塞 ISO 探测，请禁用或移除；本插件不依赖它。Linux/Docker 下本地 ISO 无需挂载，Windows 挂载失败时回退正片采样。

## 构建说明

### 方式一：GitHub Actions

- **推送标签自动构建**：`git push origin v1.0.0.9` 即自动构建并发布（会校验标签名与工程版本号一致）
- **手动触发**：在 GitHub 仓库的 Actions 页面选择 `Build Plugin`，点击 `Run workflow` 执行

构建完成后从 [Releases](https://github.com/wabisabi926/StrmAssistantLite/releases) 下载对应 tag 的 `StrmAssistantLite_v<版本>.dll`，重命名为 `StrmAssistantLite.dll` 覆盖到 `config/plugins/StrmAssistantLite.dll` 后重启 Emby。

### 方式二：本地构建

- 需要 .NET 6.0 SDK 或更高
- Linux 下可用 `build-local.sh` 生成合并 DLL；脚本依赖 root 用户目录下的 .NET 与 ILRepack

```bash
bash build-local.sh
```

构建产物为 `StrmAssistant/bin/Release/net6.0/StrmAssistantLite.dll`（已由 ILRepack 合并依赖）与同名版本化副本 `StrmAssistantLite_v<版本>.dll`，复制到插件目录即可。

### 编译 libsimple.so（中文/拼音分词器）

源码与一键脚本位于 `StrmAssistant/Tokenizer/libsimple-src/`，详见该目录 README。

## 开源协议

本项目以 **GNU General Public License v3.0（GPL-3.0）** 发布，完整条款见 [LICENSE](LICENSE)。

本项目基于社区版 [OneManJS/StrmAssistant](https://github.com/OneManJS/StrmAssistant) 及其社区分支、以及 [StrmAssistantPlus](https://github.com/wabisabi926/StrmAssistantPlus) 开发，修改部分同样以 GPL-3.0 发布。上游代码的版权归各原作者与社区贡献者所有；使用、修改或分发时请保留版权声明与许可证文本。

> GPL-3.0 允许商业使用。再分发本项目或其衍生作品时，必须继续以 GPL-3.0 提供源代码，并保留版权与免责声明。

## 声明

本项目为 GPL-3.0 开源项目，与 Emby LLC 没有任何关联，也未获得 Emby LLC 的授权或认可。本项目的目的是为合法购买并安装了 Emby 软件的用户提供额外的功能增强和使用便利。

### 使用须知

1. **合法使用**：本项目仅适用于合法安装和使用 Emby 软件的用户。使用本项目时，用户需自行确保遵守 Emby 软件的服务条款和使用许可协议。
2. **免费与授权**：本项目免费提供，无付费版本。使用、修改和分发请遵循 [GPL-3.0](LICENSE)；衍生作品须同样以 GPL-3.0 发布并保留版权声明。作者不提供付费商业支持。
3. **不包含 Emby 专有组件**：本项目未包含 Emby 软件的任何专有组件（例如：DLL 文件、代码、图标或其他版权资源）。
4. **功能限制**：本项目不会绕过 Emby 的授权机制、数字版权保护 (DRM)，或以任何方式解锁其付费功能。
5. **用户责任**：用户在使用本项目时，需自行承担遵守相关法律法规的责任。

### 免责声明

1. 本项目开发者不对因使用本项目而可能导致的任何直接或间接后果（包括但不限于数据丢失、软件故障或法律纠纷）负责。
2. 如果认为本项目可能侵犯相关方的合法权益，请与开发者取得联系。

### 星星数

[![Star History Chart](https://api.star-history.com/svg?repos=wabisabi926/StrmAssistantLite&type=Date)](https://www.star-history.com/#wabisabi926/StrmAssistantLite&Date)
