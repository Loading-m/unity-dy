# 四境烽火的人物资产预检

项目入口是 `Tools/Charpipe/charpipe`。固定采用作者 [ai-3d-character-pipeline 的 31d424b](https://github.com/bakboem/ai-3d-character-pipeline/tree/31d424bb0bc494753d91d849c9e3ebe79ef2d50b)。[MIT 许可](LICENSE.upstream)覆盖工具代码。[示例许可](https://github.com/bakboem/ai-3d-character-pipeline/blob/31d424bb0bc494753d91d849c9e3ebe79ef2d50b/examples/sample-character/LICENSE.md)另行限制角色图、模型、演示动作及展示媒体。仅在本机工具目录测试这些示例，不将其收进游戏、演示片、宣传或交付包。

## 本机预演

代码和依赖安装在 `~/.local/share/fenghuo/charpipe`。如需换设备，在工程根目录使用 Node 22.18 以上、Python 3、Git、npm、Blender 运行以下命令。安装使用上游锁文件，关闭 npm 生命周期脚本。若要隔离重装，用 `FENGHUO_CHARPIPE_HOME` 指向新的绝对路径。

```bash
Tools/Charpipe/charpipe install
Tools/Charpipe/charpipe doctor
Tools/Charpipe/charpipe test
Tools/Charpipe/charpipe demo
```

`doctor` 检查命令及 MCP 配置，不能证明远端可以提交任务。Unity 使用 FBX 和单独的 PBR 贴图，毋须安装面向网页 KTX2 压缩的可选 basisu。`demo` 用上游样例做零调用预演和本地四视图检查。它不会生成模型。

## 按同一角色准备一套图

输入目录只代表一种造型的一次修订。下例 `Blade_v01` 由四张独立图片 `front.png`、`left.png`、`back.png`、`right.png` 组成。当前 `AssetsSource/TripoReady` 中四张人物正面图对应四名不同人物，不能充当同一个人的四视图。

```bash
Tools/Charpipe/charpipe views AssetsSource/Views/Blade_v01
Tools/Charpipe/charpipe plan Blade_v01 AssetsSource/Views/Blade_v01
Tools/Charpipe/charpipe check AssetsSource/Raw/Blade_v01_rig.glb
```

- `views` 只读 PNG，输出输入指纹、尺寸、估计人物高度和边缘检查。缺图、重复像素、画布尺寸不齐、空白或极低反差将报错。身高占比相差超过五个百分点或轮廓触边提示复核。这是便于筛查的经验值。会拦截项目内已知正面原图冒充其他方向、武器原图冒充人物。新素材身份和朝向仍需视觉确认。还要看左右手、拳心、视角、五官、关节与发丝是否一致。
- `plan` 先复用预检，再调用作者的命令行生成计划。整身穿装、武器独立，`smart_mesh`、`Nexus-v2.0-20260801`、`detailed`、目标 20,000 三角面、双足 Mixamo 绑骨。此入口没有上传和付费执行分支。实际生产前核对 Tripo Studio 官方 MCP 当前参数、授权与预算。若指定路线不可用则停在计划，不自动切换高模、拆件或旧网页路线。
- `check` 调用上游 `stage2-tripo/check_glb.py`，面向未合并动作的原始人形 GLB。逐项检查 22 根核心骨骼、Mixamo 命名前缀、颜色贴图、三角数上限 22,000 和动画数零。示例 `sample_ranger.glb` 已经经过后期处理，骨骼命名有变更，严格检查会报前缀不匹配。不能拿它证明新模型通过。另验法线、蒙皮、真实握柄接触和动作。战马与兵器另验，不套人形标准。

制作自有合格模型后按 [Unity 资产投放说明](../../AssetsSource/Models/投放说明.md) 导入。GLB 不能直接投入当前 FBX 入口。上游 `mixamo to-fbx` 输出用于上传配动作的无动画骨架版本，不能替代 Unity 最终材质和动作验收。
