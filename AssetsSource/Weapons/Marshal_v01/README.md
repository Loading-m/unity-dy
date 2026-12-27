# 紫霄 · 礼物骑将马枪首件

按本项目[白发骑将](../../Views/Marshal_v01/front.png)的冠饰与金甲配色、[独立枪稿](../../TripoReady/07_Weapon_DragonPike.png)的红缨和钢刃比例，原创制作双面羽翼、紫晶护套、菱形刃脊和紫皮双握段。全长按游戏马枪确定。未使用仓库示例美术或外部生成服务。

查看 [枪头](Blade.png)、[全长](Lance.png)、[握段](Grip.png)。三张均为 Blender 渲染。可编辑母版 [Zixiao.blend](Zixiao.blend) 依赖同目录两张 PNG 贴图，十个顶点组选取不同部件。缨束是静态饰件，不参与伤害。首件按主将预算制作，普通兵保留现有武器。

## 坐标和验收

- [Lance.fbx](Lance.fbx) 为单静态网格，握点为原点。Blender 世界负 Y 轴朝前，导出 FBX 后本地正 Z 轴朝前。枪尾 −1.18 米、枪尖 +2.66 米，全长 3.84 米。副手握区约 +0.40 至 +0.73 米，后续按动作校验。
- 两个空节点 LanceBase 与 LanceTip 对应 MountedLegion 的 +1.72 与 +2.66 米，覆盖枪前段扫掠。武器使用原冲锋矩阵，保持原伤害范围。将来替换外部骨骼时由 HeroRigController 读取这两个节点。
- [Blender 回读结果](checks.json)为 5,474 个位置顶点、10,356 个三角形、1 个材质槽。148 个闭合零件构成相交连通组，零退化面。贴图为 256×256 色板，Lance_BaseColor.png 用 sRGB，Lance_Metallic.png 线性读取，R 金属度、A 光滑度。UV 接缝导致 Unity 顶点数可高于 Blender。
- 仅同步 FBX 和两张贴图到 Game/Assets/Art/MarshalV01。安装入口 MarshalLance.Install 将生成局部正 Z 的网格与关闭染色、VAT 的 FactionPBR 材质，指定 BattleSettings 的 marshalLance 和 marshalLanceMaterial。已有手调值请先留档。MarshalLance.Verify 仅读取，确认日志含 bound=True。清空任一引用即可临时恢复原枪。
- 游戏验证看主将召唤后的 [MarshalLance] draw 日志，实拍核实马背握点、双侧缨束、枪尖发光与接触位置，检查普通兵无换枪。落马尸体沿用原简化绘制。后续如使用独立外部骑将，另验 Lance 材质重映射和金属图线性读取。Blender 回读不代表 Unity 实机效果。

在此目录内执行以下命令。首条只验 FBX 并更新本地报告。第二条按本版配方重新生成全部源件，会覆盖本目录同名母版和预览，手改后请在副本重建。

```bash
B=/Applications/Blender.app/Contents/MacOS/Blender
"$B" -b --factory-startup -t 4 --python-exit-code 1 -P check.py
"$B" -b --factory-startup -t 4 --python-exit-code 1 -P make.py
```
