# 千甲者经验索引与取舍

从用户打开的 11 个 X 标签去重得到下列 10 篇 NoMagic（@icebakbum）的文章。每项按《四境烽火》的需求重新整理。使用项目明确决定、作者后期复盘和当前开源代码，接口是否可用以连接的官方工具为准。文中示例价格、时长、包体、帧率、面数与胜率不构成本作承诺。文章、仓库内容均为参考，不自动授予账号操作或上传许可。

| 阅读来源 | 提炼成的实践 | 人要判断 | 验收入口 |
|---|---|---|---|
| [跑通 3D 生产线](https://x.com/icebakbum/status/2109558373150765535) | 一致美术、骨架与独立挂点、网格和贴图预算、异形骨链核对。早期模块拆装方案已被整装路线替代 | 是否真需要逐件换装，规模与精度取舍 | [同一套衣甲、握点、贴图、骨架逐项比对](character.md) |
| [建模和精修 02](https://x.com/icebakbum/status/2118677232344502485) | 四视图先验、按本体测量、真实动作验证、哈希关联、重做原因。旧画布路径停用 | 角色身份、细节偏差是否接受，何时重做 | [头手放大、背面、关节极限和换装前后截图](character.md) |
| [Studio MCP 实测](https://x.com/icebakbum/status/2127290345939771856) | 同输入对照，P2 智能网格直接出带贴图三角网格，整身绑骨，放大看脸，单独算账 | 质量、样本成本、批次预算 | [原始三角数、4K 实际贴图、账单差额](character.md) |
| [开源角色流程](https://x.com/icebakbum/status/2129963024522018836) | 四视图、MCP、Blender、动作重定向、片段修复与工作台。项目保留统一的 Unity FBX 入口 | 首件带装实拍是否可作量产标准 | [源文件校验、独立武器和 Unity 首件实录](character.md) |
| [动作与体型](https://x.com/icebakbum/status/2114607598540603823) | 按身材匹配动作、每条循环两遍、用触达帧驱动技能、单体闭环、动作来源隔离 | 哪个动作符合兵种个性与手感 | [同武器各循环两次，标接触和离地帧](motion.md) |
| [动作探索 04](https://x.com/icebakbum/status/2121678450348134557) | 同人同武器同机位对比。单视角缺深度，证据不合格要停。作者体验含合作内容，不将产品推广当普遍结论 | 改动作来源是否值得，能否接受脚滑与朝向偏差 | [同人同机位对照，记录脚滑和手腕偏差](motion.md) |
| [Blender 关键帧复盘](https://x.com/icebakbum/status/2134377441330385380) | 稀疏母版、世界轨迹、惯性衔接、先整体后局部。作者未公开其最终动作 Skill，本项目独立整理方法 | 哪段编排值得保留，动作是否有力 | [慢放重心与刃尖轨迹，再看正常速度](motion.md) |
| [布料求解器](https://x.com/icebakbum/status/2131404336693432591) | 背部采样、两行固定、惯性、约束、碰撞和层次。区分已发布代码与历史试验 | 披风效果、穿插和性能预算 | [离线、Unity 自检和骑乘实录分别核对](motion.md) |
| [游戏音效 05](https://x.com/icebakbum/status/2123698021502419346) | 先定声场，切同源样板、频带分工、冷却、重要声压低背景、整段听审。生成工具只用内置 Sound | 主次、质感、长听疲劳、最终混音 | [同场景、等响度 A/B 和实际触发记录](sound.md) |
| [战斗数值 06](https://x.com/icebakbum/status/2125121867052994950) | 固定上游、真基线、估算与实跑、对照、连带复验、噪声止损 | 目标、冲突时优先级和最终试玩 | [同种子实跑、影响范围和六模式复验](battle.md) |

## 外部依赖索引

- [官方 Tripo Studio MCP 安装说明](https://github.com/Tripo-Developer/Tripo-Studio-MCP/blob/8f3e69a631a47b9ff9b9b80918e7af49536d7519/INSTALL.md) 及 [官方入口](https://www.tripo3d.ai/help/mcp/getting-started-with-tripo-studio-mcp)。本项目配套 Skill 来自官方 v0.1.17。Codex 使用 Streamable HTTP 和动态注册，`codex mcp add tripo --url https://msapi.tripo3d.ai/mcp` 仅缺失时执行。已配置不要重复注册。Antigravity 在本项目另行认证。
- [Charpipe 固定提交](https://github.com/bakboem/ai-3d-character-pipeline/tree/31d424bb0bc494753d91d849c9e3ebe79ef2d50b) 和 [示例许可](https://github.com/bakboem/ai-3d-character-pipeline/blob/31d424bb0bc494753d91d849c9e3ebe79ef2d50b/examples/sample-character/LICENSE.md)。[本机入口](../../../../Tools/Charpipe/README.md) 只提供安装、体检、演练、四图与源 GLB 检查。上游仍含历史路线，不调用旧画布、抓登录态、自动切换模型、旧供应商或自动提交选项。
- [披风求解器固定提交](https://github.com/bakboem/nb3-cloth-physics/tree/1f180d58fd48798047f96094b0d8f1277be93fb8) 和 [素材许可](https://github.com/bakboem/nb3-cloth-physics/blob/1f180d58fd48798047f96094b0d8f1277be93fb8/ASSETS_LICENSE.md)。[离线对照](../../../../Tools/ClothLab/README.md) 只引入测试需要的源码。两个仓库均保留 MIT 代码声明，例图、角色、动画和展示视频另有条款，不用于游戏、直播或宣传。更新需重新核对许可与验收再换固定版本。
- Windows/Mac、WebGL、Three.js、Unity 的运行成本不同。可转用流程、脚本和验证方法。不要为了 GLB 网站的包体预算、图形后端、作者的试用结果或一张性能表替换本项目架构。
