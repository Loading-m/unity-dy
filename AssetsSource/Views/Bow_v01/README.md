# 青衫弓手 · Bow v01

[四向原始设定](turnaround.png) · [正](front.png) · [左](left.png) · [背](back.png) · [右](right.png)

成年女弓手，深青交领、短束发、护腕、青玉腰扣、前后分开的战裙。薄肩甲与肘部软袖留出拉弓空间，短马尾给背部箭袋留出空间。四视图同一人、同一身衣甲。左视图鼻尖朝左，右视图朝右。换国色优先用袖子和战裙，保留肤色、头发、铜饰、皮甲、玉扣和长靴。深青在暗部可能触发材质的深色保护，四国读色有待实机验证。

弓、箭矢、箭袋均在[寒星装备](../../Weapons/Archer_v01/README.md)中独立制作。左手持弓，右手扣弦。正背图能看到空握孔，侧面受裙色遮挡。即使模型生成成功，仍需在 Blender 检查拇指和握孔方向、右手扣弦动作、额发及发尾、箭袋背带、转身抽箭和裙摆分腿。不能由图片判断手指已正确绑骨。

本目录只包含本地原画和预检证据。[计划](plan.txt)不上传。生成时要逐一使用四张方向 PNG，保留整张原图供复核，不能将四人合图当作单一输入。核对当前任务与首件验收记录，避免重复提交。

在工程根目录运行以下命令复查。分图脚本默认逐像素核对现有文件，只有在空目录恢复四张 PNG 时才加 `--write`。分图全高 786 像素，宽 500 像素，四个左边界 x 分别为 40、501、985、1466，不做镜像、缩放或补画。

```sh
d=AssetsSource/Views/Bow_v01
node "$d/extract.cjs"
Tools/Charpipe/charpipe views "$d"
Tools/Charpipe/charpipe plan Bow_v01 "$d"
python3 .agents/skills/fenghuo-production/scripts/review.py check "$d/review.json"
```
