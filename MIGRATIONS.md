# 配置迁移策略

本文约束设置结构变更、旧配置兼容与迁移代码的退场规则。目标是：用户升级不丢设置，同时不让迁移代码无限累积。

- 当前配置结构：schema v1。
- 配置前缀：`StrmAssistantLite`（`StrmAssistantLite.json`、`StrmAssistantLite_MediaInfoExtractOptions.json`、`StrmAssistantLite_MetadataEnhanceOptions.json`、`StrmAssistantLite_ExperienceEnhanceOptions.json`、`StrmAssistantLite_NetworkProxyOptions.json`、`StrmAssistantLite_IntroSkipOptions.json`）。
- 与 StrmAssistantPlus 的 `StrmAssistant*.json` 完全分离：**Lite 不存在从 Plus 配置升级的路径**，首次启用即按当前结构写入新文件；从 Plus 切换过来需要在新前缀下重新配置。
- 兼容基线：只支持 Emby 4.11.0.28 及以上，不保留 4.9 / 4.10 的配置分支。

## 现行机制

1. `OptionsSchema` 在插件配置目录记录 `StrmAssistantLite_options_schema.json`（按 Lite 配置前缀命名），当前 `CurrentVersion = 1`。
2. 版本文件缺失时视为当前结构；损坏时保留原文件且不回写；版本高于当前插件（降级）时不回写、不降版本。
3. `LegacyConfigGuard` 只检查选项 JSON 的**根级旧平铺键**（如 `GeneralOptions`、`ModOptions`、`EnableImageCapture`），不会把新版嵌套结构误判为旧配置。检测清单同样按 Lite 前缀命名（`StrmAssistantLite.json` 等），Plus 的 `StrmAssistant*.json` 不参与检测，两套配置互不干扰。
4. 命中旧键时插件拒绝加载，日志给出明确提示：先备份该配置文件，删除后重新启动；需要保留原设置时按当前分组结构手工改写。
5. 未命中旧键且 schema 可写入时，初始化成功后记录 schema v1。
6. 中文搜索索引方案检查（`MigrateChineseSearchOptions`）与配置布局无关，继续保留，每次启动执行；标记文件为 `StrmAssistantLite_chinese_search_last_seen_version.txt` 与 `StrmAssistantLite_chinese_search_migrated_2_2_0.flag`。
7. **新增可选字段不视为需要迁移的结构变更**：只加字段、不搬路径，保持 schema v1，不写迁移；旧配置缺字段时使用默认值。只有移动、重命名或改变旧字段语义才升级 schema 并写迁移。
8. **删除可选字段或整组设置同样不升级 schema**：旧配置 JSON 中的残留字段反序列化时被忽略。Lite 中如 `DoubanAssistOptions.DoubanAccessToken`、`PluginOptions.ScheduledTasks`（常用任务）、`DirectLinkOptions.EnableMultichannelAudioCompatibility`、社区评分来源枚举的 `Douban` 值都属于这一类，无需迁移。已移除的枚举值在加载时由 `MetadataEnhanceOptionsStore.NormalizeDeprecatedValues()` 降级为「不干预」并写回，日志留一条警告。

## 默认值与语义归一（不升 schema，不写迁移代码）

以下变更只是默认值或取值归一：旧值在解析时（必要时保存时）自动归一，不改变配置结构，无需升级 schema。

| 引入版本 | 配置项 | 处理 |
|---|---|---|
| 1.0.0.2 | `StrmAssistantLite_NetworkProxyOptions.json` 的 `ScrapeProxyWhitelist` | 旧默认（仅 TMDb / TVDB）解析时升级为含 IntroDB / TheIntroDB / TheOtherDB 的新默认；自定义值不变 |
| 1.0.0.7 / 1.0.0.8 | `StrmAssistantLite_IntroSkipOptions.json` 的 `Scrape.UnifiedIntroDbProviders` | 旧默认 `IntroDb,Tidb`、`IntroDb,Tidb,Todb`、`Todb,IntroDb,Tidb` 解析时归一到 `IntroDb,Todb,Tidb`，保存设置时写回；自定义顺序保持（想让 Todb 优先请用 `Todb,Tidb,IntroDb`） |
| 1.0.0.5 / 1.0.0.6 | 计划任务 Id（非配置字段） | 任务类型与 Key 改 Lite 专属，Emby 任务 Id 随之变化；已自定义的触发器重置为默认、旧 Id 历史记录不再显示 |

> 说明：1.0.0.5 / 1.0.0.6 之前 Lite 与 Plus 的计划任务类型同名，同机并存时会共用任务 Id 并互相顶替；此后 Lite 任务类型统一为 `LiteXxxTask`、Key 为 `StrmAssistantLiteXxxTask`。

## 已删除迁移（4.0.0.0，Plus 时期）

| 迁移 | 范围 | 行数 |
|---|---|---|
| `MetadataEnhanceOptionsMigration` | 元数据增强平铺 → 9 个分组；3.0.0.55 / 3.0.0.74 评分调整 | 485 |
| `MediaInfoExtractOptionsMigration` | 媒体信息提取平铺 → 分组；截图后处理 v2；HDR 分组（3.0.0.62） | 343 |
| `ExperienceEnhanceOptionsMigration` | 体验增强平铺 → 分组；界面功能组 v2 | 326 |
| `PluginOptionsMigration` | 主设置首页平铺 → 分组 | 166 |
| `NetworkProxyOptionsMigration` | 网络与直链跨文件搬入独立 Tab | 108 |

另外删除了插件级旧迁移：`MigrateLegacyOptionGroups`（GeneralOptions/ModOptions 拍平、分钟字段、配置迁移目录）与 `MigrateImageCaptureExcludeContainers`。合计约 1600 行迁移代码及对应测试。

Lite 删除了图像捕获与独占提取、元数据缓存等相关选项组及对应迁移类。片头片尾自 1.0.0.2 起恢复，配置为独立文件 `StrmAssistantLite_IntroSkipOptions.json`（新结构，无旧布局迁移）。

## 从 Plus 迁移到 Lite

- 两套插件使用不同 PluginId、程序集名与配置文件名，可同机并存，配置互不覆盖。
- Lite 不读取 Plus 的配置文件，也不做跨前缀迁移：需要在新前缀下重新填写设置，或手工复制 `StrmAssistantLite*.json` 后按当前字段结构核对。
- Lite 不再提供设置页的「配置导出 / 导入」，跨机迁移直接复制 `StrmAssistantLite*.json` 即可。

## 旧配置保护边界

- 只检查根级键；新版嵌套结构中的同名字段不会误报。
- JSON 损坏不按旧配置处理，交给 Store 自身解析逻辑；不会因此拒绝启动。
- 如果手工用旧 JSON 文件覆盖当前配置，必须同时删除 `StrmAssistantLite_options_schema.json`，否则版本门会认为配置已是当前结构而跳过保护。

## 未来结构变更

再次调整配置结构（移动 / 重命名 / 改语义；仅新增可选字段除外）时：

1. `OptionsSchema.CurrentVersion` +1。
2. 新增迁移，并以 `OptionsSchema.StoredVersion < CurrentVersion` 作为执行条件。
3. 迁移必须幂等、带 flag 与 `*.legacy.bak`，缺失文件时安全降级，日志记录迁移键数量。
4. 在本文件登记范围、结构变化、引入版本与预计退役版本。
5. 只保留当前 major 线内的迁移。

## 发版检查清单

- [ ] 本次是否移动/重命名设置路径或改变旧字段语义？是则递增 `OptionsSchema.CurrentVersion`、补迁移并登记本文件；仅新增可选字段不升 schema。
- [ ] 配置前缀是否仍为 `StrmAssistantLite`，与 Plus 保持分离？
- [ ] 旧配置保护是否仍能识别被删除迁移覆盖的旧布局？
- [ ] 全量测试与实机启动（含缺失 schema、已有 schema 两条路径）通过。

## 明确不做

- **不为了减少代码行数合并设置分组或跨页搬设置**：这会改变 JSON 路径，反而制造新迁移。
- **不做纯表驱动的迁移重构**：收益是行数，风险是用户设置静默丢失。
- **不在补丁版本里静默提高最低升级版本**：升级门槛变化必须进 major 的 Release Notes。
