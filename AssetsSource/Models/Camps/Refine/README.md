# 军帐离线精修与交付

## 交付范围

三座帐分别使用各自的 Studio 原件。只在本目录做 Blender 离线整理、转格式和质量检查。源图、提交回执和 GLB 均留在相邻的 `Source/<批次>/`，这里的脚本不联网、不提交任务，也不改写原件。没有原件的营位不放占位模型。

| 批次 | 导出前缀 | Unity 锚点 X、Y、Z（米） | 障碍半径上限 | 正常导出半径 |
| --- | --- | --- | --- | --- |
| Command_v01 | CampCenter | 0，0.60，45.75 | 4.50 | 4.43 |
| West_v01 | CampLeft | −14.50，0.60，44.95 | 3.82 | 3.75 |
| East_v01 | CampRight | 14.50，0.60，44.95 | 3.82 | 3.75 |

每批通过检查后，Unity 只需 `Deliver/<批次>/` 中的 FBX 和本批实际存在的贴图。可编辑母版是已打包贴图的 `.blend`。保留 `manifest.json`、`geometry.json`、`materials.json`、`Previews/` 作溯源、复核及预览，避免把母版、预览图、临时文件一并放进 Unity 的 Assets。

## 重跑

在本文件所在目录执行。已用 Blender 5.3.1 核查中军，其他安装位置可指定环境变量 `BLENDER_BIN`。以下门向和下沉量只适用于本次中军原件。

```sh
python3 -B source_review.py Command_v01
bash run-offline.sh Command_v01 inspect
bash run-offline.sh Command_v01 finish --front 90 --bury .045 --note 'From_090 exposes the paired red curtain, lintel, and posts. Right roof tear and horizontal doorway wood require inspection.'
bash QA/check.sh Command_v01
```

1. 初核 `review.json` 的四向 SHA-256、对应文件、`studio.json` 的概念图记录、任务成功状态、模型与导出关系、实际 GLB 摘要。只取送审通过的文件。旧尝试 JPG 不会因为文件名相近而入选。不同文件哈希不能证明左右视角正确，仍需看图。
2. `inspect` 产物在 `Working/<批次>/<GLB 摘要前 16 位>/`，`compass.json` 的 `directory` 指向本次检查。逐一看 `From_000.png`、`From_090.png`、`From_180.png`、`From_270.png`，与正背面原图比对门帘、门柱、缝线、侧面绳结。需要时追加 `inspect --angles 60 75 90 105 120`。用露出正门且两边柱脚最对称的视角作为 `--front`，依据帐裙和木桩决定 `--bury`（米）。两翼独立判定。
3. `finish` 将本批所有顶点投影到地面，在包含绳桩的最小包围圆内居中并等比适配。保留面数、UV 和原始分裂法线，回读 FBX 比对各面角的位置、UV 与法线。材质从同一 GLB 的嵌入图提取，保存后回读。完整输出才进入 `Deliver`，旧版移去 `Working`，相同回执和参数且摘要一致则复用已检查的输出。
4. `QA/check.sh` 校验源文件、交付件与脚本摘要，并用母版对四边各 16 段测地，按预览相机检查单面剔除风险。完整输出在 `Logs/<批次>.placement.*`。检查脚本不读写任何游戏数据。

## Unity 导入建议

- 目标为 1 单位等于 1 米，Y 向上，正门朝世界 −Z。FBX 使用 `-Z` 前向和 `+Y` 上向，单位写入文件。中军在隔离 Unity 工程使用 `useFileScale=true`、`globalScale=1`、`bakeAxisConversion=true` 时，Blender 正门 +Y 导入后指向 Unity +Z。**营位根节点保持零旋转和单位缩放，Canopy 模型子节点绕 Y 旋转 180°，只做一次。** 两翼保持相同导出轴向。用实际顶点转换到营位根节点局部后对照 `geometry.json` 的 `placement`，其中各坐标和预览均已按旋转完成后的目标朝向记录。
- 导入法线，切线用 MikkTSpace，独立建材质并禁用 FBX 自动查找材质。已有障碍半径覆盖全部绳桩，不建议用扫描所得的原始面作碰撞体。
- `_Albedo.png` 用 sRGB。切线空间 `_Normal.png` 为 OpenGL 正绿，按 Normal Map 导入，保持绿通道方向。线性 `_MetallicSmoothness.png` 的 R 是金属度，A 是光滑度，保留输入 Alpha。已将 glTF B 通道金属度与 G 通道粗糙度乘对应系数，并对粗糙度取反，避免再次乘系数或反转。只在有真实 `_AO.png` 时接入遮蔽。中军三张 4096²，法线和光滑度倍率均为 1，缺少 AO。
- 在游戏里核查门面朝来路、左右门柱落地、远近缩放时绳索稳定、行军不穿桩、遮挡淡出后材质恢复。单面默认按源材质设置。若近景实际出现针孔透光，再单独比较双面材质及背面法线处理，避免全局改动。

## 中军检查记录

源 GLB 摘要为 `e67d85cc855ba09e0a65aa74f662f270e84adfedc8423fe608a0edcdd6312e15`。一个网格、一个材质、30,688 个三角面。回读 92,064 个面角，UV 最大偏差为 0，位置最大偏差为 0.00000034 米，法线方向最小余弦为 0.9999928。原件有接缝、少量退化面和局部同向边，保留原始表面。四个机位采样估算，单面剔除后可能露空的首个交点占约 0.05% 到 0.31%，需在 Unity 实际材质下复核。

中军局部包围盒由 (−3.809, −0.045, −2.293) 到 (3.809, 4.328, 2.348)，桩脚预埋 45 毫米。对平地采样的帐边最低点中位数 −0.3 毫米，95 分位 +7.1 毫米，最高 +14.5 毫米。若使用现成的地面接触阴影，可从局部 XZ 中心 (0, 0.057)、半宽深 (3.66, 2.20) 米开始调。中军顶端世界高度约 4.93 米。

正门双红帘、门柱、侧面补丁和右侧屋面破损保留。原图门内有桌案和卷轴，Studio 原件把内景简化成暗面和横木，模型只适合营外观察，不支持走进帐内。此处未补建物体。

Unity 隔离导入复核记录为 30,688 个三角面、22,683 个导入顶点、4.43 米半径。三张贴图按 BC7、BC5、BC7 压缩，各有 13 层 mip。已查看 Unity Metal [近景](../GameCheck/Preview/CampCenter_Near.png) 和 [竖屏图](../GameCheck/Preview/CampCenter_Portrait.png)，红帘朝向、右侧屋面破损和锚桩落地一致。此结果只覆盖中军单件导入，完整战斗场景和正式包需分别验证。

可看 [近景](Deliver/Command_v01/Previews/Near.png)、[正面](Deliver/Command_v01/Previews/Front.png)、[竖屏 3:4 近焦](Deliver/Command_v01/Previews/Portrait_3x4.png) 和 [竖屏 3:4 广场视角](Deliver/Command_v01/Previews/Court_3x4.png)。后两张采用 1080×1440、垂直视场 54°、缩放 1.18，分别瞄准场地 Z=38 和 Z=34。这些均为 Blender Cycles 单资产预览，不包含游戏地形、士兵、遮挡逻辑和 HUD。正式实机结果另行记录。

## 左营检查记录

源 GLB 摘要为 `928cdd588f7f1d5a81b26703663d80d133e19311fa1adb6c661ab222e379c753`。单脊深苔色弓弩帐，正面左箭束、右圆盾、草檐，背面封闭。室内箱架简化成暗面和木条。单材质、21,642 个三角面，三张 4096² 贴图，未给 AO。FBX 回读 64,926 个面角的 UV 最大偏差为 0，位置最大偏差 0.00000034 米，法线方向最小余弦 0.9999998。

根节点局部包围盒从 (−2.627, −0.036, −2.935) 到 (2.632, 2.913, 2.722) 米。四侧按 16 段做顶点统计时，正门中部由于顶点稀疏，有一段最低顶点高出地表 0.2265 米。沿每边中间 81% 的宽度，分别用 321 个切面测量真实三角面边线，落地前的底沿最高值 0.035925 米，按 0.036 米预埋后 1,284 处均接地。沿用根节点地表高度 0.60 米，无需另作下沉。可选接触阴影的 XZ 中心为 (0.003, −0.058)，半宽深为 (2.52, 2.67) 米。

```sh
python3 -B source_review.py West_v01
bash run-offline.sh West_v01 inspect
"${BLENDER_BIN:-/Applications/Blender.app/Contents/MacOS/Blender}" -b -t 3 --factory-startup --disable-autoexec --offline-mode --python-exit-code 3 --python QA/skirt.py -- West_v01 90
bash run-offline.sh West_v01 finish --front 90 --bury .036 --note 'From_090 exposes the straw awning, arrow bundle on the left and round shield on the right. Skirt P95 is .035925 m. Rear is closed.'
bash QA/check.sh West_v01
```

[Blender 近景](Deliver/West_v01/Previews/Near.png)、[3:4 竖屏预览](Deliver/West_v01/Previews/Portrait_3x4.png) 和 [Unity 隔离导入近景](../GameCheck/Preview/CampLeft_Near.png) 均已核查。Unity 实测 30,703 个导入顶点、21,642 个三角面、半径 3.75 米，世界高度 0.564 至 3.5126 米。

## 右营检查记录

源 GLB 摘要为 `7668ffa4106a792c27525cf94b69aee2cfc58493dffa3741eb4665ee6a4eb5a4`。深赭色横脊军需帐，正面左侧粮袋和木箱，右侧挑檐下有毡卷，背面三幅帘。原始检查角度 90°，单材质、22,491 个三角面、三张 4096² 贴图。圆形障碍留 7 厘米余量，锚点 (14.5, 0.60, 44.95)，局部包围盒从 (−3.205, −0.032, −2.704) 到 (3.205, 2.645, 2.097) 米。四根主柱和右侧挑檐两根斜撑均已落地。接触阴影可从 XZ 中心 (−0.004, −0.299)，半宽深 (3.02, 2.10) 米开始调整。

第一版保存在 `Archive/East_v01/StudioFit_01/`，可复核 Tripo 原件中的悬空物。最终交付只取 `Deliver/East_v01/`。第二版把现有 16 个独立部件分成五组，只做整组平移，保留原来 30,674 个顶点、22,491 个三角面、UV、贴图和法线。改动范围为 2,127 个顶点，未增加任何表面。每个组件的范围、平移量和落地结果保存在 `geometry.json` 的 `seating.groups`。

| 组件 | 初始底端相对地面 | 精修后 |
| --- | --- | --- |
| 桌腿、横档、桌面及两只碗 | +83.87 毫米 | −3.14 毫米 |
| 入口桶及桶箍 | +80.73 毫米 | −3.27 毫米 |
| 藤篮 | +58.81 毫米 | −3.19 毫米，避开桌腿 |
| 后桶及桶箍 | +52.55 毫米 | −3.45 毫米，避开后柱 |
| 原先悬于碗上的木板 | +650.67 毫米 | −3.34 毫米，移至入口，门槛露出约 44 毫米 |

修订版 FBX 回读 67,473 个面角，UV 最大偏差 0，位置最大偏差 0.00000024 米，法线方向最小余弦 0.9999998。原始三张 PNG 的摘要和第一版相同。[正面入口](Deliver/East_v01/Previews/Entrance.png)、[背侧](Deliver/East_v01/Previews/Rear.png)、[竖屏预览](Deliver/East_v01/Previews/Portrait_3x4.png) 只包含原件。原件没有封闭的室内地板，Blender 单件预览地平线以下可见背景。另见 Unity 隔离检查 [入口低机位](../GameCheck/Preview/CampRight_Floor2.png) 和 [背面](../GameCheck/Preview/CampRight_Back.png)。实景地面承接了桌桶，桌上两碗位置正常，后帘完整。低机位曾见远处建筑阴影映到红帘，Unity 侧单独检查双面深度与投影。

原 GLB 中军采用单面材质，左营和右营采用双面材质。右营入口低机位的采样中，若强制剔除背面，可能露空的比例达到约 27%，尤其要复核后帘的颜色和阴影。隔离 Unity 工程同步了双面阴影和深度通道，复查同机位的新版图，红帘已无远处楼阁轮廓。正式包仍需复核相同角度。

## 三件一致性检查

以下操作从本目录执行。东营用单独入口，若发现已精修成品则只验证，不重导出。若成品缺失且有首版归档，脚本读取已验证归档恢复。新建一份完整离线副本时，保留相邻的 `Source/`、此目录下生产脚本、`QA/`、`Deliver/` 和 `Archive/`。只有从零重做时才需重新生成首版，FBX 和母版可能包含新的时间元数据，请保留已经交付的原始清单。

```sh
bash QA/east-final.sh
python3 -B QA/inventory.py
```

[交付回执](QA/receipts.json) 同时覆盖三组 Studio、人工选图记录、独立模型和导出 ID、GLB、脚本、FBX 与导出清单摘要。脚本从 GLB 读取内嵌图，逐张比对图源和最终 PNG 校验记录，并核对东营首版归档。共 74,821 个三角面、9 张 4096² 贴图、35 份清单内文件。核心 5 个导出脚本未变，右营最终清单额外记录 `QA/east-seat.py`。旧回执后续不要追加点数等统计内容，以免改变已确认文件的摘要。
