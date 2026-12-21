# 武藤游戏｜《杀戮尖塔 2》角色模组

武藤游戏是《杀戮尖塔 2》的非官方角色模组。面对敌人的下一次攻击，你可以让怪兽留场承伤，也可以把它们当作素材，融合召唤更强的怪兽。联机时，打出「双打模式」还能和队友共用怪兽场。

模组包含 **126 张角色相关卡牌**，其中 **7 张为多人限定**。开局前可以自定义奖励候选池，决定这局冒险有机会获得哪些牌。

**[下载武藤游戏 v0.1.4](https://github.com/shamumumu/ThermalVortex-Mod/releases/download/v0.1.4/ThermalVortex-v0.1.4.zip)** · [下载 BaseLib 3.4.10（官方 ZIP）](https://github.com/Alchyr/BaseLib-StS2/releases/download/v3.4.10/BaseLib.v3.4.10.zip) · [安装步骤](#下载与安装) · [历史版本](https://github.com/shamumumu/ThermalVortex-Mod/releases)

## v0.1.4 更新重点

「无限泡影」有了专属演出。能力生效时，泡膜会包住敌人的意图图标。等到敌人的行动被无效时，虎爪才会划破泡膜。封印和破裂各有一段音效。

「无限泡影」「落穴」和下列四张牌都换了新卡图。这四张牌的中英文名称也已更新，卡牌效果和数值不变。

| [v0.1.3](https://github.com/shamumumu/ThermalVortex-Mod/releases/tag/v0.1.3) 旧名 | v0.1.4 新名 |
|---|---|
| 断路护符兽 | 烬翼蛾 |
| 休眠磁场兽 | 缄默修女 |
| 教导的惩罚 | 冥界的天秤 |
| 旧神 努茨 | 陨星女神 努茨 |

[完整更新说明与 SHA-256 校验文件](https://github.com/shamumumu/ThermalVortex-Mod/releases/tag/v0.1.4) · [对比 v0.1.3 和 v0.1.4 源码](https://github.com/shamumumu/ThermalVortex-Mod/compare/v0.1.3...v0.1.4)

## 下载与安装

适用于 Windows Steam 版《杀戮尖塔 2》**0.114.0 或更高版本**。武藤游戏与 BaseLib 分开下载。**BaseLib 3.4.10 及以上版本不再需要兼容助手（BaseLib Compatibility Helper）。**

1. 退出游戏。在 Steam 库中右键《杀戮尖塔 2》，选择「管理 → 浏览本地文件」打开游戏根目录。
2. **从 BaseLib 3.4.8 或 3.4.9 升级**时，先将旧版 BaseLib 和配套的 `BaseLibCompatibilityHelper.dll`、`BaseLibCompatibilityHelper.json` 一起移到 `mods` 目录外备份。只覆盖同名文件会留下旧助手。
3. **安装 BaseLib** 时，将 [BaseLib 3.4.10 官方 ZIP](https://github.com/Alchyr/BaseLib-StS2/releases/download/v3.4.10/BaseLib.v3.4.10.zip) 中的 `BaseLib.dll`、`BaseLib.json` 和 `BaseLib.pck` 解压到 `mods/BaseLib/`。已有 3.4.10 或更高版本时跳过此步。
4. **安装武藤游戏** 时，将 [ThermalVortex-v0.1.4.zip](https://github.com/shamumumu/ThermalVortex-Mod/releases/download/v0.1.4/ThermalVortex-v0.1.4.zip) 里的 `ThermalVortex` 文件夹放入 `mods`。升级前先将旧的 `mods/ThermalVortex` 移到 `mods` 目录外备份。
5. 确认文件路径为 `游戏根目录/mods/ThermalVortex/ThermalVortex.dll`。启动游戏，按提示启用 BaseLib 和武藤游戏，在角色选择界面选择「武藤游戏」。

联机参与者请使用相同的游戏、武藤游戏和 BaseLib 版本。

> 当前源码构建的模组要求 BaseLib **3.4.10 或更高版本**。已发布的 v0.1.4 安装包仍声明最低版本为 3.4.8。若暂时保留 BaseLib 3.4.8 或 3.4.9，请保留该版本配套的兼容助手。

## 怪兽场

怪兽召唤后留在场上，拥有独立生命。初始有 **3 个怪兽位**，部分效果可以扩展容量。受到敌人攻击时，通常先消耗玩家格挡，再由场上怪兽从右向左承伤。

你可以让怪兽留场防御，也可以把它们用作素材，或主动回收它们来触发离场效果。

### 多人协作

打出「双打模式」并选择队友后，本场战斗中双方的怪兽可以一起承伤、接受治疗，也可以一起用作融合素材。手牌、各自的牌堆和额外牌组仍然独立。

| 多人限定牌 | 获取方式 |
|---|---|
| 百臂无形手、王牌圣杯、双打模式、次元通道、熔岩魔神 | 多人局的主牌奖励候选 |
| 挚爱永恒 | 多人局的额外怪兽，可通过符合条件的战斗奖励或商店获得 |
| 笑脸 | 由「百臂无形手」赠予队友的衍生牌，不进入普通奖励池 |

[查看 7 张多人限定牌的效果与升级](ThermalVortex/docs/card-effects-summary.md#多人限定)

## 融合与额外牌组

单人模式有 **17 种额外怪兽**，多人模式有 **18 种**。获得的额外怪兽保存在本局的额外牌组中，每场战斗开始时重新准备。满足召唤条件后，可以通过融合等卡牌将它们召唤到场上。

额外怪兽可通过战斗奖励卡包、商店购买卡包和休息处「祈祷」获得。不同融合方式可以使用场上、手牌、抽牌堆、弃牌堆或消耗堆中的素材。可用来源与结算时机以牌面说明为准。

**v0.1.3 新增**　持有「佩尔之翼」时，可以献祭整个额外牌组卡包。在商店确认献祭仍会扣款并计入购买次数，取消则保留库存和原价。

## 玩法体系

| 体系或卡牌 | 玩法特色 |
|---|---|
| 电子体系 | 场上没有电子龙时，可以零费打出电子龙。额外卡组的电子龙随素材数量成长，一起加入光荣的进化吧！ |
| 千年体系 | 收集被封印的五种躯干、逐渐解锁全新的能力。生者为过客，死者为归人。 |
| 珠泪体系 | （待开发）美丽！强大!不老不死！ |
| 升月体系 | （待开发）命运把我们东挪西移、将军、杀子，最后一一收进虚无的匣中。 |

（PS:未完成的体系只会影响选牌模式体验、并不影响常规角色使用。）

## 开局奖励池构筑

可以使用标准奖励池，也可以在开局前为本局构筑奖励候选池。自定义候选可包含武藤游戏及原版五位角色的合法奖励牌。冒险中的随机奖励会从本局候选池中抽取，实际起始牌组为 **11 张**。

- **自由构筑**。候选池包含 70–90 种主牌和 10 种额外牌。5 种主牌与额外怪兽「导爆」为固定项，可自选其余 65–85 种主牌和 9 种额外牌。
- **Genesis**。在 **240 分共同预算**内，为核心牌、支援牌和额外怪兽分配积分。
- **单人三选一**。通过选包和补选完成本局候选池。
- **多人共享选卡**。2–4 名均选择武藤游戏的玩家可以共同选卡。

预设支持保存、复制和重命名。构筑时可以按来源、稀有度和类型筛选候选牌。

## 文档

- [玩法系统](ThermalVortex/docs/gameplay-systems.md)
- [卡牌实际效果](ThermalVortex/docs/card-effects-summary.md)
- [关键词与能力](ThermalVortex/docs/keywords-and-powers.md)
- [从源码构建](BUILDING.md)
- [第三方组件与素材说明](THIRD_PARTY_NOTICES.md)

## 制作与反馈

制作者为 [shamumumu](https://github.com/shamumumu)。模组使用 C#、.NET 9、Godot 4.5.1、BaseLib 和 Harmony。

本项目为非官方同人模组。部分角色、卡名、图像、动画和音效取材于相关作品，美术与演出也包含 AI 辅助制作及素材加工。详见[第三方组件与许可说明](THIRD_PARTY_NOTICES.md)。

遇到问题或有玩法建议，欢迎[提交 Issue](https://github.com/shamumumu/ThermalVortex-Mod/issues)。反馈时请附上游戏版本、模组版本、同时启用的其他模组和复现步骤。涉及卡牌结算时，可以附上卡名与截图。
