# 自有测试直播间的 Chrome 采集器

独立进程，仅适用于你有权观看并采集的自有测试直播间。在项目根目录运行。游戏、中控、直播伴侣和 Chrome 都由你管理，脚本不会启动或重启它们。

## 准备

- Mac 上已有运行中的 Google Chrome，允许本机调试。启动时仅读取标准目录下的 `DevToolsActivePort` 连接地址，要求端口为 `9222`。端点缺失或授权失败会退出，不会更改设置、扫描端口或读取其他标签页。
- Chrome 当前会话能正常观看指定网页直播间。直播伴侣的登录状态不能代替浏览器会话。请在采集前自行确认观看权限。不要把 Cookie、完整链接或登录信息填进命令。
- 脚本使用本机打包后的 `Build/Fenghuo.app/Contents/Helpers/Runtime/node` 和 `Adapters/DyHub/node_modules/ws`。新源码副本需先按[开发与复核](../../README.md#开发与复核)准备依赖和本机包。
- 只接受数字网页房间号。它是 `https://live.douyin.com/` 后面的 `web_rid`。如果是仅 App 内可见的测试间，或页面跳转到别处，本模块可能不能采集。

## 由房主启动与停止

在下面的命令中将“网页房间号”替换为自己的数字房间号。保留终端窗口。**默认接收文字弹幕、点赞和礼物**，中控接入后真实礼物可能立即参与结算。

```sh
./Adapters/ChromeRoom/run.sh --room 网页房间号
```

1. 仅在准备好接入时启动。请核对 Chrome 的本次调试授权提示，按需确认。采集器在现有 Chrome 新建专用观看页，不会开播、代点播放或发送互动。若正常观看需要手动播放，由你在该页操作。
2. 查看 [本机状态](http://127.0.0.1:18080/health)。进入 `receiving` 表示已解析到推送包，包内可能没有可用互动。请保留专用页，刷新、跳走或关页会导致本次采集结束。
3. 在中控「弹幕服务」填写同一个数字房间号，选择 `ws://127.0.0.1:18080/ws`，准备好后点「连接弹幕服务」。若中控已在重连，可能自动接入。真实事件可能改变游戏状态。中控直连和独立转换器只选一条。
4. 在采集器终端按 **Ctrl+C**。等待退出提示，然后自行关闭专用观看页。脚本只释放本进程的监听、移除临时观察器并分离调试会话。中控可能继续显示等待重连。

| 可选参数 | 效果 |
| --- | --- |
| `--port 18090` | 使用中控备用端口。此时状态页也要使用 18090。端口被占用会直接退出。 |
| `--internal-room 内部场次号` | 已知本场内部数字 ID 时建议指定。此值与网页房间号可能不同。未指定时锁定专用页首条匹配推送连接的 `room_id`，拒绝其他场次。 |
| `--no-gifts` | 仅本次运行关闭礼物接收，保留文字弹幕和点赞。旧参数 `--gifts` 仍可用于明确开启，两者不能同时使用。 |

## 观众加入和礼物匹配

观众可通过弹幕指令、点赞免费参与，无需加入粉丝团或送礼。连接采集器只需要选择已授权的数字房间号和本机端点，继续校验来源、房间、事件去重和已有的屏蔽名单。参见[抖音直播玩法准入规则](https://developer.open-douyin.com/docs/resource/zh-CN/interaction/introduction/live-play/creation)。

观众先发本局国号加入。主播从「礼物与设置」选择本房间实际收到过的礼物原名，保存名称与启停状态。服务按已启用的名称匹配新互动，未匹配、已停用或未入国的礼物只计助威。调试版与发布版均关闭按价值自动分档。详见[战局与礼物规则](../../Docs/战局设置与玩法联动.md)。

## 隔离调试

用独立的 `FENGHUO_DATA_DIR` 和空闲回环端口，可用 `FENGHUO_PORT=0` 让系统分配端口。避免使用正式服务正在重连的采集端口。需要验证存档或重连逻辑时先按[隔离检查](../../Docs/正式档与演练档检查.md)执行。

使用独立 Node 转换器时，测试服务和转换器选择相同的 `FENGHUO_ROOM_ID`，将转换器的 `FENGHUO_INGEST_WS` 指向临时服务的 `/ws/ingest`，将 `DYHUB_WS_URL` 指向独立的本机采集端。中控直连与独立转换器只选一条。

## 识别状态

| 字段 | 如何判断 |
| --- | --- |
| `phase` | `waiting-browser` 等待浏览器或页面，`waiting-socket` 等待符合条件的直播连接，`waiting-push` 尚未收到推送包，`receiving` 已收到推送，`quiet` 超过 90 秒无新推送。 |
| `clients` | 当前本机订阅连接数。为零时不会缓存待发事件。 |
| `gifts` | 默认值为 `true`，表示已启用礼物解析与转发。实际能否收到礼物仍取决于网页会话和上游推送。 |
| `frames` / `pushFrames` | 处理的二进制帧数和识别出的推送包数。 |
| `chatEvents` / `likeEvents` | 通过校验和事件 ID 去重的文字弹幕、点赞消息条数。一次点赞消息可包含多个赞。 |
| `giftMessages` | 推送中识别出的 `WebcastGiftMessage` 条数，包含连击进度和收尾通知，在业务校验和去重前计数。 |
| `giftEvents` / `giftDuplicates` | 通过校验和去重的礼物消息条数，以及因事件 ID 重复跳过的条数。两者都不等于实际礼物份数。 |
| `events` / `notDelivered` | 筛选去重后的事件数和没有可用订阅者的事件数。转发无游戏回执，最终接收请看中控的实时事件日志。 |
| `refused` / `invalid` / `dropped` | 房间校验拒绝的连接数、解析失败数、页面队列丢帧数。持续增长时请停用并核对页面及协议。 |

中控的“采集器已连接”只说明本机 WebSocket 已连接。ChromeRoom 不读取登录凭据，因此通常显示“登录未确认”。只有上游明确报告登录后，服务才会把 `loggedIn` 设为真。“礼物待验证”表示本次连接尚未收到有效礼物，接收功能仍默认开启。实际接收与最终结算请分别核对中控日志和结算增量。

如果 `pushFrames` 持续增加但 `giftMessages` 为零，只能确认本次连接未看到标准礼物消息。请核对当时是否有人送礼及专用观看页的登录状态，参见 [DyHub 的礼物说明](https://github.com/ymstar/dyhub#常见问题)。若 `giftMessages` 大于 `giftEvents + giftDuplicates`，检查礼物开关、房间校验和字段完整性。若 `giftEvents` 增加，仍需检查订阅连接和游戏端的映射及去重。

新版接收端用 `X-Fenghuo-Room-Status: 1` 订阅 `roomStatus`。连接时、阶段变化时及每 30 秒发送采集状态，旧客户端仍只接收互动事件。状态消息不参与战局，也不增加互动计数。断线、换房或连续 90 秒没有直播推送后，各通道回到待验证状态。若协议更新、网页改用 Worker 或其他推送路径，观察器可能收不到数据。采集器不尝试切到其他房间或自动重启 Chrome。

## 实现和范围

- CDP 只创建和附加一个专用目标。为避免读取请求头，在该页加载时临时包装页面的 WebSocket 构造函数，仅给匹配的直播推送连接添加接收监听器。不启用全量网络记录，不访问 Cookie 或存储，不截取发送内容。停止后恢复原构造函数。异常中断后观察器有超时清理，关闭专用页也可清理。
- 网页地址、连接中的房间号和每条消息的内部房间号逐层校验。只传出候选二进制帧与必要状态，解码时保留十进制字符串 ID。对照 [DyHub 的字段定义](https://github.com/ymstar/dyhub/blob/main/src/proto/douyin.proto.ts) 和 [事件格式](https://github.com/ymstar/dyhub/blob/main/src/types/events.ts)，使用 Node 内置 gzip 解压和本地 Protobuf 字段读取器。没有引入外部采集程序或协议库。
- 仅实现游戏接收端用到的 DyHub WebSocket 子集。无账号管理、发送接口、补发或持久化。礼物名称、编号、分组和单价对照 [DyHub 标准化代码](https://github.com/ymstar/dyhub/blob/main/src/pipeline/normalizer.ts)。单价以 `diamondCount` 为准，兼容 `diamondValue`。缺少必要标识或名称的礼物不转发。
- 连击采用 [DyHub 的计数方式](https://github.com/ymstar/dyhub#事件长什么样)，优先用 `repeatCount`，缺失或为零时使用 `comboCount`，至少按 1 份处理。`groupCount` 保留原意，不再次乘入总数。`combo` 表示礼物支持连击。无分组的独立单份可以通过，无分组的多份进度或结束消息会被拦截。游戏端按原有用户、礼物名和分组键计算增量，只有高于已结算总数的部分会计入。
- 出口限定本机回环地址，拒绝带浏览器 Origin 的订阅。接口没有客户端身份认证，其他本机程序仍可能订阅。只在可信环境中使用，使用完立即停止。状态页和终端不打印用户、互动内容、原始帧或调试地址。

## 离线基础测试

```sh
Build/Fenghuo.app/Contents/Helpers/Runtime/node --test --test-timeout=10000 Adapters/ChromeRoom/basic.test.mjs
```

只用临时回环端口、内存中的页面环境、通用二进制字段和零消息包。没有真实 Chrome、直播间或游戏连接，没有观众互动样本。测试不覆盖 Chrome 实际授权、抖音当前页面、真实业务消息解析、连击结算和中控端到端接收。

另有 [状态回归测试](health.test.mjs)。它只发送本机控制消息，使用临时端口和独立存档。可通过环境变量 `FENGHUO_TEST_SERVER` 指定重新编译的 Fenghuo.Server 可执行文件的绝对路径。未指定时跳过 .NET 测试，仅检查 Node 转换器。

```sh
Build/Fenghuo.app/Contents/Helpers/Runtime/node --test --test-timeout=25000 Adapters/ChromeRoom/health.test.mjs
```
