# 玄铁 · 步兵兵器

[刀盾与枪头](Xuantie.png) · [刀镡与环首](Hilt.png) · [兽面](Taotie.png) · [盾背](Back.png) · [枪头和红缨](Point.png)

按项目独立[刀](../../TripoReady/05_Weapon_Saber.png)、[盾](../../TripoReady/06_Weapon_Shield.png)、[枪](../../TripoReady/07_Weapon_DragonPike.png)的造型设定与战斗手位制作。三件武器各自拥有可编辑的 Blender 母版、FBX 文件和顶点组。角色不含在源件中。

| 模型 | 原件与导出 | 位置顶点 | 三角面 | Unity 局部位置，单位米 |
|---|---|---:|---:|---|
| [环首雁翎刀](Saber.png) | [Saber.blend](Saber.blend) · [Saber.fbx](Saber.fbx) | 1,876 | 3,584 | 右手原点，刃根约 +0.189，刀尖 +1.056，刃朝负 Y。刀背和刀尖有微弧 |
| [兽面圆盾](Shield.png) | [Shield.blend](Shield.blend) · [Shield.fbx](Shield.fbx) | 4,048 | 7,600 | 左手原点，后握杆竖直，盾面基部中心 +0.10，半径 0.364，兽面外缘最前约 +0.196 |
| [红缨长枪](Pike.png) | [Pike.blend](Pike.blend) · [Pike.fbx](Pike.fbx) | 3,044 | 5,700 | 右手原点，左手在 +0.31 至 +0.55 的光杆区，握点约 +0.446。刃根 +1.713，枪尖 +2.23，尾椎 −0.95 |

刀的两面都有刃线、起脊和凹槽，尾环中空，交叉缠柄与护手分组。圆盾带立体双角兽面、獠牙、卷须、八辐骨架、铆钉、回纹和盾背竖握把。长枪有独立钢刃、铜套、金翼和多层丝束。红缨目前是随杆移动的静态造型。它与礼物骑将用的[紫霄马枪](../Marshal_v01/README.md)长度、握法和扫掠范围不同。

## 导入与复核

- 约定 Blender 负 Y 轴朝前，正 Z 轴向上。游戏局部正 Z 轴从握点指向尖端或盾面，正 Y 轴朝上。导出只含一个未绑定、单位缩放的网格。左右手应分别按握点校正，刀尖与枪尖的扫掠和盾的受击范围仍由战斗脚本控制。无轴向空节点依赖。
- 每件一个材质槽，三件共用本目录下 512×512 的 [Albedo](Albedo.png) 和 [Metallic](Metallic.png)，与弓手套件同名贴图不同。颜色图按 sRGB 读取，金属图按线性读取，R 表示金属度，A 表示光滑度。图集有针对木料、皮革、青钢、铜金、玉石、丝缨的分区。部分批量着色器只读颜色图，游戏反射以实机材质为准。
- [FBX 回读](checks.json)检查三个文件的单位、原点、柄与刃的相对长度、盾半径、材质、UV、退化三角、闭合零件和饰件接合。金饰与本体之间保留结构搭接。Blender 的位置顶点数与 Unity 因法线和 UV 接缝拆分后的数值可能不同。展示图是本地 Cycles 预览。Unity 另验近景握刀与持盾、举盾受击、双手滑杆、刃尖命中、收招与阵亡留场。
- 在本目录运行第一条仅更新回读结果。第二条从母版渲染八份 PNG。第三条重新制作模型并覆盖母版、图集和 FBX，手调后请在独立版本目录操作。

```sh
/Applications/Blender.app/Contents/MacOS/Blender -b -t 4 --factory-startup --python-exit-code 1 -P check.py
/Applications/Blender.app/Contents/MacOS/Blender -b -t 4 --factory-startup --python-exit-code 1 -P render.py
/Applications/Blender.app/Contents/MacOS/Blender -b -t 4 --factory-startup --python-exit-code 1 -P make.py
```

[制作与检查记录](review.json)包含来源、版本指纹、费用和待实机验收项。制作未外传素材或消耗生成额度。
