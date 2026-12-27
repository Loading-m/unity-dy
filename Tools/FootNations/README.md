# 九款新步兵的离线精修与验收

这个目录只处理已交接的 Tripo Studio 全身着装原件。武器单独装配。交接方先验四视图、批次、Smart Mesh Nexus v2 和 Mixamo 双足绑定。工具核对文件指纹及网格身份，不能仅凭文件内容证明原图审批、授权或来源。全程使用本机现有 Blender、Charpipe、Node、Python 3.10+、Pillow。无需连接 Studio、启用插件或付款。

## 批次与输入

| 国家 | 独立新件 |
|---|---|
| 齐 | Blade_Qi_v01、Pike_Qi_v01 |
| 楚 | Bow_Chu_v01、Pike_Chu_v01 |
| 燕 | Blade_Yan_v01、Bow_Yan_v01 |
| 赵 | Blade_Zhao_v01、Pike_Zhao_v01、Bow_Zhao_v01 |

从含 Tools 的隔离目录运行。每批放到 `AssetsSource/Models/Characters/<批次>/`。目录里先放 `<兵种>_Source.glb` 与 `studio.json`，后者的 `source_sha256` 必须对应交接的原件。示例中的兵种为 Blade。无回执的特殊情况只能显式传入由交接方独立给出的 SHA-256，复检仍需要该值。

```sh
Tools/FootNations/batch.sh refine Blade_Qi_v01
Tools/FootNations/batch.sh verify Blade_Qi_v01
```

先运行一件，核过外观及实机再批量用。若已有同批回执，重复执行将核验原件、交付及证据。遇到指纹冲突、旧款身份重用、导出不完整、命名不符、额外材质贴图或面数超限会停下。保留现场并核对，不要覆写既有回执或自行减面。

## 交付和质检

- 调用原版 `Tools/Charpipe/refine-marshal.sh --fbx`，其中 `refine_body --target-tris 0`。原件不写回。核对三角面总数、每个三角面的 UV 角、FBX 骨骼与逆绑定、双手挂点、单材质、单 UV、指骨和原色像素。现有流程接收不超过 22,000 面的单体、至少 2K 方形底色图。带有额外法线或金属粗糙图时，需先复核法线方向及纹理通道，再另行处理。
- 批次目录最后产生 `foot-report.json`，同目录有 `<兵种>.fbx`、`<兵种>.blend`、`Albedo.png`、`geometry.json` 和 `source-check.log`。检查 `fixture=false`，首件状态为 `offline_checked_pending_visual_and_unity`。两款受光复验件采用后状态为 `offline_checked_face_pass_accepted`。按 `evidencePath` 找运行目录，在其中 `Build/Verification/<兵种>_v01/` 查中间件和实测记录。遇到非空 `needsReview` 要逐项复核。未经实机验收不要替换成品。
- `geometry.json` 原始坐标和旧格式字段不变。`calibration` 用 Unity 的腿链均长 0.812 米与髋部原点估算尺寸，前向为 Unity +Z。这个换算只作对照，FBX 未再缩放。`sides` 含脚底、膝朝向、肩高、手腕、挂点、握点、掌面距离，`lowerArmor` 为臀腿外壳截面。握点使用指节和卷指估计，武器在 Unity 独立挂接后仍需复查。
- 先看 `Views/Front.png`、背面、左右侧、`Quarter`、`Phone` 和 `Face`，再看 `Grip_Left`、`Grip_Right`、`ShoulderCheck`、`Skirt`、`SkirtArmOnly`、`Step` 与 `StepFront`。后几项为抬臂、迈步压力检查，只在内存中摆姿并复原，不写入角色动作。掌握位置和甲裙穿插最终还要看兵器、奔跑、攻击和退场。
- 若发现手部权重连到两腿间衣片，工具仅在精修副本的蒙皮权重和关节索引中解耦，保留 `Before` 目录供对比。衣片识别不清会记录在 `armor-weights.json`。调整前后几何描述必须相同，蒙皮数组之外的字节必须相同。十个静态视角的逐通道均方根差小于 0.1 色阶，像素变化比例低于万分之五。原色图与 UV 单独精确比对。
- 没有眼球骨时，眼高字段保持空。实际查看 840×840 的 `Views/Face.png`，从原图顶部第 0 行开始读左右瞳孔中心行号。下方命令的最后两项换成实际读数。输出带该图指纹与估算眼高，另存到运行目录，勿改已登记的证据文件。

```sh
Tools/FootNations/batch.sh eyes Blade_Qi_v01 419 417
```

## 最终九款的核验与复现

每批使用 `batch.sh` 分派到留档版。V1 适用于齐枪、楚弓、楚枪，V2 加入两侧衣衩验权，适用于齐刀、燕刀、赵弓、赵枪。V3 仅用于赵刀，V3d 仅用于燕弓。V3b、V3c 为压力检查中间件。

赵刀和燕弓还要保留独立的 `<兵种>_Skin.glb` 及 `neutral-audit.json`。预检使用同一 Python 环境重新运行 `Tools/Charpipe/normalize-neutral.py --check`，仅对已核对原件的三个孤点读取临近的同面绑定。赵刀原三角形第 862 面共线，保留三点且逐个角法线均有效。燕弓 8397 号点的六个相邻面方向抵消，仅在六个原为零的角使用所属面法线。

楚枪、赵刀采用 `Build/Verification/FacePass/Test1` 的逐角面部受光版。采纳记录在各批 `foot-report.json` 的 `faceApproval` 下，`Build/Verification/BeforeFace` 保存调整前的 Blender 源和回执。脚本用原脸正面照片定义区域，只调整连续法线。法线之外的面序、蒙皮、UV、位置和颜色均单独复核。重复执行在 BeforeFace 的独立目录生成新对照，不会替换已定稿的 FBX。选新的复现组名以避免覆盖。

```sh
Tools/FootNations/batch.sh roster
Tools/FootNations/batch.sh face Pike_Chu_v01 Replay02
Tools/FootNations/batch.sh face Blade_Zhao_v01 Replay02
```

完整验收目录保留 Tools、AssetsSource 及对应的 Build/Verification。汇总表和机读明细在 `Build/Verification/FootNations/九款原件离线验收.md` 和 `InfantryLedger.json`。实测 Replay01 回读两件 FBX，几何与拓扑、UV、蒙皮及法线层和底图均与采用版相同。Blender 写入的文件时间等信息可能不同。原证据缺失或任一指纹冲突均须停止复核，不应通过改写回执规避。

## 旧样复现

`Trial/Seed/<兵种>_v01/<兵种>_Source.glb` 只允许登记在 `legacy.json` 中的原件。下列命令始终写到 `Trial/Runs`，每份同名旧样只作流程复验。所有旧样都标记 `fixture=true`。不得挪到新款目录。详见 `Trial/检查记录.md`。

```sh
Tools/FootNations/foot.sh trial Blade
Tools/FootNations/foot.sh trial Pike
Tools/FootNations/foot.sh trial Bow
Trial/verify-samples.sh
```

最后一条命令按固定的三份首轮完整记录核验指纹和旧版行为。要检查其他运行结果，使用 `python3 -B Tools/FootNations/review.py trial-check`，后接三份精修后旧样的 `foot-report.json` 路径。
