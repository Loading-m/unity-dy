# 四国主将的离线接入与复核

这条管线只读本地原料，不请求生成、付费、上传、启动对局或改写共享战斗配置。先按项目 Skill 完成整身穿装、独立武器、同一角色四视图及官方 Tripo Studio Smart Mesh Nexus v2 的审核与绑骨。每个体型独立处理，不能把旧角色改色后当作新角色。

## 模型与顺序

| 战场编号 | 阵营 | 原料目录，位于 AssetsSource/Models/Characters | 预制体目录，位于 Game/Assets/Art |
| --- | --- | --- | --- |
| 0 | 齐 | Marshal_Qi_v01 | MarshalNations/Qi |
| 1 | 楚 | Marshal_Chu_v01 | MarshalNations/Chu |
| 2 | 燕 | Marshal_Yan_v01 | MarshalNations/Yan |
| 3 | 赵 | Marshal_v01 | MarshalV01 |

各目录最少要有同一成品的 `Marshal_Source.glb` 和 `Marshal_PBR.glb`。前者有标准双足骨架，后者提供法线和金属粗糙贴图。先肉眼检查 UV 展开和脸部，再检查原料底色 SHA-256 和每个三角面角的 UV 逐点一致。两者一致也可能同时包含烂 UV。不要把同一角色不同重拓扑版本的材质和骨架拼在一起。

## 从项目根目录执行

已有隔离副本、已安装固定提交的本地 Charpipe、Blender 和指定版本 Unity 是前提。按本机实际路径设置 `BLENDER`、`UNITY_EDITOR`、`FENGHUO_CHARPIPE_HOME`。Unity 命令会打开指定工程的编辑器批处理，保持该工程关闭。

```bash
Tools/MarshalNations/refine.sh --smoke
Tools/MarshalNations/editor.sh SmokeImport
```

第一条用赵将原料，输出只进 Build。第二条先验赵将，在编辑器内测试临时副本的校准，再把现有赵将 FBX 与三张图导入独立随机临时目录并复核动作和披风。结束后自动删除临时目录。以上两条均不写入新国家。

每一国真实原料齐备后单独执行。将 Qi 替换为 Chu 或 Yan 可处理另外两国。

```bash
Tools/MarshalNations/refine.sh Qi
Tools/MarshalNations/editor.sh InstallQi
Tools/MarshalNations/editor.sh ReviewQi
Tools/MarshalNations/editor.sh CheckSeats
```

- 精修使用仓库已有的面朝向归一、脸与躯干及双臂权重工具，保留原拓扑，不强减面，导出 `Marshal.blend`、`Marshal.fbx`、`Albedo.png`、`Normal.png`、`MetallicGloss.png`、`geometry.json`、`provenance.json` 和 `cuff-audit.json`。金属图使用 R 通道，光滑度使用 1 − 粗糙度放入 A 通道。重复处理默认拒绝覆盖。核实需重生成时可显式添加 `--replace-derived`，只针对上述八个衍生文件。
- 导入保持 Generic 骨架、未合并骨骼和独立枪，识别肩、肘、腕、指节、左右握点。保持盔甲及布料原色，单独设置阵营披风和鞍具。将身只缩放蒙皮子层，不改战马、枪长、攻击距离或共享碰撞规则。肩高按穿靴待机姿势测量到双侧上臂骨起点中值，单位比例对齐 1.400 米，默认实际乘数 0.87，约 1.218 米。发冠以及羽翎不参与定标。报告中的 crown 是含发冠网格最高点，headBase 是头骨起点，均不能直接当作眼线。
- 上马、落马、步战、缩枪、踉跄、倒地、起身持续复用同一套骨骼与双手约束。使用运行时枪和马鞍，未复用他人体型烘焙的动作。披风按本人坐姿背部重采样，指挥将显示披风，普通护骑只使用本国轻骑服装，不带主将旗或披风。
- 在 `Build/Verification/MarshalNations/` 检查每国 JSON、六格 `*-poses.png` 与 `*-shoes-poses.png`。体型、面部、握枪、衣摆、披风、枪头、马镫和倒地均需复核。脸部特写暂时隐藏前景枪头。六格按当帧骨骼和每顶点最多四个蒙皮权重重算，避免同编辑器帧内多次拍照沿用旧姿势。绳缰采用与战场相同的两条曲线和手部锚点，用临时线段检查连接。拍摄场景独立，不含战场光照和实况 UI，不能当作实机录像或直播间验收。

## Blender 材质与迁移核验

新三将的 `Marshal.blend`、`Albedo.png`、`Normal.png`、`MetallicGloss.png` 要保存在同一目录。贴图用 Blender 的 `//` 相对路径。底色用 sRGB，切线空间法线用非颜色数据，金属光滑图保留独立通道，红色为金属度，粗糙度等于 1 减 Alpha。原始法线分辨率齐为 2048，楚燕为 4096。三套底色及金属光滑图均为 4096。Unity 导入时底色上限为 4096，两张数据图上限为 2048。

单独复制这四个文件至另一个位置，保留末级文件夹名称，如 `Marshal_Qi_v01`。在项目根执行以下检查，把最后一个参数换成副本所在的目录。

```bash
"/Applications/Blender.app/Contents/MacOS/Blender" -b --factory-startup --disable-autoexec --python-exit-code 1 -P Tools/MarshalNations/blend-pbr.py -- verify "副本路径/Marshal_Qi_v01"
```

成功输出 `PBR OK`、三角面数、骨骼数和三张图的实际尺寸。命令会从新目录重新加载外部图，检查贴图节点、遮罩通道、色彩空间、骨架及引用路径。精修时的 `link` 只处理独立衍生目录，不会重写官方原件。

## 全套启用

在四国造型全部审核后，依次执行。

```bash
Tools/MarshalNations/editor.sh PublishNations
Tools/MarshalNations/editor.sh VerifyNations
Tools/MarshalNations/editor.sh ProofAll
```

全套校验包含四个不同预制体、四份背部网格、各国 FBX 与纹理去重和源文件对照、肩高与落地、61 组极限姿势、766 个步战及上下马动作样本、120 帧战马联动和路由检查。通过后生成 `Game/Assets/Resources/Siege/MarshalNations.asset` 并挂接齐楚燕，赵继续从既有外部模型目录取原将。礼物主将、殿前守将共用主将路由。护骑和常规骑兵走下述独立路由。胜利仪式的拔旧旗和插新旗由刀盾兵和长枪兵承担，仍由军团管线负责。没有完整配置时保留旧单将项目兼容行为，不能据此宣称四国已接入。

## 防止衣摆跟手

在躯干与手臂精修之后，`trim-cuff.py` 按衣料连通片检查手臂和下身混合权重。报告 `beforeReview` 表示修前存在的可疑区域，不能仅按计数自动删除。目测判定衣摆被指骨或小臂牵动后，为这一件原料单独固定原料摘要、连通片边界、面数和所属大腿骨。仅去除误挂的手臂影响，再按原下身比例归一。齐将单独审核左右绿摆，楚将单独审核左右红甲裙。燕将审核左右侧甲与前甲、蓝边，以及相连腿甲和裤边。后两处还限制高度、所属侧、原大腿骨权重和实测顶点数。核对各人物的握枪、步战、上马、侧后衣摆及 `*-seat-poses.png`，再决定是否调整。原始文件不受影响。

每名主将在 `VerifyNations` 里另有 1,092 组骑步配对动作。以两档身高和左右转身，检查突刺、横扫、回身的枪握位可达性及两手间距。该项以技能角度和动作进度单独驱动骨骼，未运行战斗、礼物事件或命中结算。步战短握超出前臂可达范围时，向持枪人的引导肩方向略收枪，避免双手挤在一处。收枪不会主动增加枪尖前伸长度。

## 轻骑和护骑

先取得军团管线已核实的 `Game/Assets/Art/NationalArmy/{Qi,Chu,Yan,Zhao}_Pike/`。引用原有 `Pike.fbx`、`Albedo.png` 和适用的 PBR 贴图，保留原 GUID 并与军团同一份图共用。燕对应 `Pike_v01` 原件，其他三国对应 `Pike_国名_v01`。采用各自的独立非 VAT 材质与预制体，不改原始兵装、军团材质、骑枪、战马和主将披风。人物待机时轻骑肩高约 1.359 米，主将高约 3%。乘马时同一鞍位会带来躯干比例和姿势差异，不按冠饰或头顶强行压低骨盆。

以燕为例，其他国家替换方法后缀。前三项只做单件复核和截图。

```bash
Tools/MarshalNations/editor.sh InstallRiderYan
Tools/MarshalNations/editor.sh ReviewRiderYan
Tools/MarshalNations/editor.sh CheckInstalledRiders
Tools/MarshalNations/editor.sh CheckSeats
```

单件结果 `Yan-rider.json`、`Yan-rider-thumb-poses.png`、`Yan-rider-shoes-poses.png`、`Yan-rider-seat-poses.png`。骑乘检查在 120 个姿势中比较枪根和掌心、靴和镫位、缰绳与两侧马嚼及左手。seatGapP10、P50 与 P90 是衣物下表面相对鞍面的距离，负值可含被遮住的长下摆，需结合近景核对，不可直接用作骨盆调整量。没有护骑配置的空槽不会回退到其他国家或主将外形。

八个审核过的角色均齐备，再完成最后两项，和主将配置同步上线。

```bash
Tools/MarshalNations/editor.sh PublishPikes
Tools/MarshalNations/editor.sh VerifyPikes
```

各次演武或编辑器中，实际出场的国家、身份及骑乘或步战组合首次绘制时打印 `[RiderDraw] seated` 记录。核查 `nation`、`role`、`body`、`vertexCount`、`pose`。marshal 和 palace 应为专属主将，escort 和 cavalry 应为对应国家的长枪骑兵。真实对局不增加此类诊断。离线导入和截图不替代实际战场试跑。

## 集成清单

在已完成的独立工程根执行以下命令。第一条输出经过筛选的移交路径，第二条输出同一批文件的指纹，第三条只核对来自军团资源的共享依赖。需要分组时可用 `--part scripts`、`--part generals`、`--part source` 或 `--part riders`。

```bash
python3 Tools/MarshalNations/manifest.py
python3 Tools/MarshalNations/manifest.py --hash
python3 Tools/MarshalNations/manifest.py --part shared --hash
```

只迁移清单中的相对路径。新增的 Unity 文件和文件夹需要一并保留对应的 .meta。

- `Tools/MarshalNations/`
- `Game/Assets/Editor/MarshalBody.cs`、`MarshalBody.Nations.cs`、`MarshalBody.Proof.cs`、`MarshalBody.Pikes.cs`、`MarshalBody.Saddle.cs`
- `Game/Assets/Scripts/Presentation/MarshalNations.cs`、`MountedBodyRig.cs`、`MountedCombat.cs`、`PalaceGuard.cs`、`MountedLegion.cs`、`MountedPikes.cs`
- 经核验的三个新原料与精修目录中的白名单文件、`Game/Assets/Art/MarshalNations/`、`Game/Assets/Resources/Siege/MarshalNations.asset`
- `Game/Assets/Art/MountedPikes/`、`Game/Assets/Resources/Siege/MountedPikes.asset` 与军团管线交付的原版 `NationalArmy` 资源。不要用轻骑验证副本覆盖军团目录。

不要迁移临时导入目录、Library、日志、授权或私密元数据。不要覆盖外部模型目录、战斗设置、原战马或原赵将资源。真实验收另看各国进场、上马、交战、落马及延续步战、王旗台每个守国的殿前将、胜利插旗和远近镜头切换。
