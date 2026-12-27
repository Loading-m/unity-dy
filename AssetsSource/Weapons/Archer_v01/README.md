# 寒星 · 弓手三件

[整套效果](Hanxing.png) · [握把细节](Handle.png) · [箭镞](Point.png) · [箭羽](Vanes.png)

按项目的[反曲弓设定](../../TripoReady/08_Weapon_RecurveBow.png)和实机弓弦位置制作。弓臂采用乌漆角片、鎏金云纹、青石镶座与朱红丝缠把。箭尖、羽片和丝箍均有实体厚度。背袋有内壁和袋底，金边、铆钉、明线、嵌饰和四支朝下的存箭可在母版中选择。三件都能单独替换。随手和飞行的箭使用独立模型，袋内的存箭是静态装饰，不反映弹药计数。

| 名称 | 母版与导出 | Blender 回读三角数 | Unity 局部锚点，单位米 |
|---|---|---:|---|
| [角弓](Bow.png) | [Bow.blend](Bow.blend) · [Bow.fbx](Bow.fbx) | 4,840 | 握柄中心为原点，上下系弦槽中心为 (0, ±0.68, −0.15)，末端装饰外延到 ±0.715 |
| [冷箭](Arrow.png) | [Arrow.blend](Arrow.blend) · [Arrow.fbx](Arrow.fbx) | 678 | 箭尾槽中心为原点，镞尖中心为 (0, 0, 0.87) |
| [箭袋](Quiver.png) | [Quiver.blend](Quiver.blend) · [Quiver.fbx](Quiver.fbx) | 6,704 | 外底中心为原点，口沿中心为 (0, 0.62, 0)，长半径 0.095，短半径 0.08265 |

Blender 正 Z 向上、负 Y 朝前。FBX 约定正 Y 向上、正 Z 朝前。每件导出为一个未倾斜、单位缩放、单槽、无骨骼网格。母版按部件设置顶点组。双手弓的倾斜、张弛、箭尾与两端实时弦在运行时处理，没有重复制作静态弦。

三件共用 512×512 分区 PBR 图集。[Albedo](Albedo.png) 按 sRGB 读，使用暖金、青漆、皮革、木料、丝、羽、玉和钢材的分区纹理。[Metallic](Metallic.png) 按线性读，R 为金属度，A 为光滑度。使用 Unity 时留意材质是否采样金属图。自定义着色器只接底色时，金属反射会与 Blender 展示图有差异。不要将展示图作为人物贴图或飞行弹体。

## 复查

[离线结果](checks.json) 来自 Blender 5.3.1 重新读取三个 FBX。检查物件数量、原点、尺寸、UV、材质、闭合壳、法线连续、非退化面、弭和箭尖。按网格零件间的三角面接触分组，角弓及冷箭各一组，箭袋一组、独立存箭四组。造型零件之间有意搭接，非面向 3D 打印的实体布尔并集。第一轮曾查出一支存箭接触内底，已上提并通过复测。上面的图片是 Cycles 资产展示，实际搭箭、拉满手型、跑动、松弦回弹、箭尖命中和遮挡需用 Unity 录像另验。

在本目录执行，第一条只读源模型并更新检查结果。第二条从母版重渲染七张图。第三条从配方重新制作母版和导出文件，会覆盖手动修改，请先复制到新版本目录。

```sh
/Applications/Blender.app/Contents/MacOS/Blender -b -t 4 --factory-startup --python-exit-code 1 -P check.py
/Applications/Blender.app/Contents/MacOS/Blender -b -t 4 --factory-startup --python-exit-code 1 -P render.py
/Applications/Blender.app/Contents/MacOS/Blender -b -t 4 --factory-startup --python-exit-code 1 -P make.py
```

来源、制作参数、版本指纹、离线结果与尚需实机验收的范围记录在 [review.json](review.json)。本套仅在本地 Blender 制作，未上传素材或消耗 Tripo 积分。
