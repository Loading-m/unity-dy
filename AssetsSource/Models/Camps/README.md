# 三印台的三款军帐

这些是本项目定制的古代军帐外景。造型参考古装战争场面，具体篷顶、红帘和摆设均为美术设计，未按考古遗址复原。军帐固定在占领区后方，碑牌和军令的坐标未变。各帐都是障碍物，门内陈设只做外景，人物不能进帐。中军大营、左营、右营各用一顶主帐，另六顶侧帐复用左右营资产。九顶军帐的摆放与避障见 `CampSite.Layout`，可争夺的营地仍为三处。

| 帐名 | 批次 | 外形 | 三角面 | 实际半径 / 避障半径 | Studio 余额变化 |
|---|---|---|---:|---|---|
| 中军大营 | [Command_v01](Source/Command_v01) | 深靛曲檐，红帘，兽首脊饰 | 30,688 | 4.43 / 4.50 米 | 2,995 → 2,870 |
| 左营 | [West_v01](Source/West_v01) | 苔绿单脊，草檐，箭束和圆盾 | 21,642 | 3.75 / 3.82 米 | 2,870 → 2,745 |
| 右营 | [East_v01](Source/East_v01) | 赭红军需帐，粮袋、木箱、桶和短檐 | 22,491 | 3.75 / 3.82 米 | 2,745 → 2,620 |

本次只做三单，已导出。三件共 74,821 三角面，9 张 4096×4096 贴图。见[积分记录](charges.json)。所有造型、四图质量及参数由 AI 根据项目要求代选，尚待用户验收画面。请勿因清理导出目录或重装开发工具而再次提交生成。

## 复核顺序

1. 每批的 `concept.png` 为项目新制单体参考，`Originals/` 保留四向源图，根目录 `front / left / back / right.png` 为核过朝向、比例、基线后实际送审的文件。中军批次里早期试转的 JPG 两个侧面方向重复，已排除。右营第一次的原图高度差超出预检容差，按同一基线等比配准，详见 `registration.json`。两种配准脚本只供追溯，不需要在交付件上执行。
2. 同一个物件的四个视图只交给官方 Tripo Studio MCP。Smart Mesh Nexus v2 采用三角形、精细贴图与 PBR。静物不绑骨。核对 `preflight.json`、`review.json`、`studio.json`、`*_Studio.glb` 及 [Blender 复核结果](Refine/QA/receipts.json)。生成、导出分别留有任务号与幂等键，不含下载私链或登录凭据。
3. [精修、回读和复跑说明](Refine/README.md)。可编辑母版在 `Refine/Deliver/<批次>/`。中军与左营门内陈设经生成模型简化为暗面和横木。右营初版桌椅、桶离地，已将完整组件落到地面，板材平移为门槛。见 [右营复核](Refine/Deliver/East_v01/geometry.json) 和留存的第一版 `Refine/Archive/East_v01/StudioFit_01`。归档不参与 Unity 构建。
4. 发布只使用 [FieldCamps](../../../Game/Assets/Art/FieldCamps) 内已核对的 FBX、贴图和材质。FBX 到 Unity 后，Canopy 绕 Y 轴旋转 180° 使入口朝战场。使用 `Fenghuo/CampPBR`，保留原色、法线、金属度及光滑度。镜头经过屋顶时局部退隐，仍保留落地阴影。可在 BattleSettings 的三营机位和前瞻距离中调构图。
5. 需要重新保存场景时，在项目副本打开 Unity，执行「Fenghuo / 导入 Blender 四关战场」，再执行「Fenghuo / 验证战场寻路」。已包含成品的版本无需重新保存或生成。

在项目根目录运行以下命令可离线核对原件、四图、导出、母版、交付件和场景引用。仅凭哈希无法判断观感，另需在三营交战、过营行军和低档画质下实机核验。

```sh
python3 .agents/skills/fenghuo-production/scripts/camp_assets.py
```
