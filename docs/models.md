# 模型与语音

## 鲸鲸陪玩

用「寻迹 · 鲸鲸陪玩」快捷方式启动。右侧会显示「鲸鲸陪玩」，可点「试听鲸鲸」检查声音。原音色预热期间会标明使用 Windows 中文语音。游戏中轻按 ～ 打字，按住 ～ 说话，松开后先出字幕，再读出回答。开始下一次提问、按 Esc 或切出游戏会停止朗读。点「朗读开」切换静音。到「模型与语音」可关闭角色。

需要看图时选「连接并附图」，每次提问将问题和一帧画面交给选定的模型。使用「仅文字」就不会自动附图。开启角色后，模型还会收到由人设文件头部生成的几句角色风格说明。原始人设正文、麦克风录音和参考音频不发送给 WorkBuddy。没有接入 QQ 或摄像头。主动看图、记忆和状态的独立开关见[陪玩设置](companion.md)。

可用以下启动参数连接单独安装的 [OhWhale v0.1.0a1](https://github.com/chauko0423/ohwhale-deploy/releases/tag/v0.1.0a1)。

```powershell
.\GameAgent.Next.exe --workbuddy --ohwhale "D:\OhWhale" --whale-python "D:\WhaleEnv\Scripts\python.exe"
```

目录示例请替换为本机路径。只指定 `--ohwhale` 或用「选择哦鲸鲸目录」读取 `persona/default.md` 时采用 Windows 中文语音。额外指定 `--whale-python` 会运行该解释器和对应目录下的推理代码，请仅使用可信安装。启动前准备 Python 3.12、原项目的语音依赖、GPT-SoVITS 固定源码与修补、下载清单中的 9 个文件和默认参考音频。含英文的按键名另需在 `runtime/nltk_data` 放入 NLTK 官方 cmudict、averaged_perceptron_tagger、averaged_perceptron_tagger_eng 的 ZIP，解压 cmudict 词典和英文标注器 JSON。核对来源见 [NLTK 索引](https://github.com/nltk/nltk_data/blob/gh-pages/index.xml)。

语音进程用私有管道接收回答，只在内存中传回 WAV，不开放 HTTP 接口。预热或合成失败时自动尝试系统中文语音。双击主程序的普通启动方式保留默认助手。

寻迹每次启动默认使用本机问答。只用本地攻略可直接提问。需要完全关闭外部连接和组件下载时，使用 `GameAgent.Next.exe --offline` 启动。

## 云端与桥接

### 用鹊桥连接 WorkBuddy 或 Codex

1. 在本机启动 Magpie，先在网关里连接所需账号。寻迹通过网关调用模型，无需在寻迹中登录 WorkBuddy 或 Codex。
2. 打开「云端与桥接」中的「Magpie / 本机网关」。程序会尝试从 `%USERPROFILE%\.config\magpie\gateway.json` 识别本机端口，默认地址为 `http://127.0.0.1:3425/v1`。首次打开会从本机查询 `GET /v1/models`，不发送问题或画面。若网关要求认证，只填网关密钥，再点「刷新模型」。
3. 点「WorkBuddy」或「Codex」按 `workbuddy/`、`codex/` 前缀筛选，再从下拉框中选模型。列表为空时先检查网关账号和地址。目录查询只接受数字回环地址，如 `127.0.0.1` 或 `[::1]`。
4. 程序优先按目录声明的原生接口选择协议。缺少声明时，`codex/` 默认使用 Responses，其他模型默认使用 Chat Completions。可按网关实际支持情况手动更改。

用 `GameAgent.Next.exe --connections` 可直接打开连接页。启用前可核对模型和协议，改动模型、地址或密钥会重置附图选项。

### 用自定义 API

选择「自定义 API / OpenAI 兼容」，填写可信服务提供的基础地址（如 `https://api.openai.com/v1`）、完整模型 ID 和所需的 API Key。密钥只填在密钥框。远程地址必须用 HTTPS，本机回环可用 HTTP。选择 Chat Completions 或 Responses 后，程序分别调用 `/chat/completions` 或 `/responses`。请核对最终地址，客户端不跟随重定向，也不使用系统代理。

### 测试、启用和分享范围

- **测试文字连接** 会实际发送「请只回复 OK。」这条短消息，不附图，不会切换问答服务。文字测试成功不能证明该模型支持图片。
- **本次启用** 后，默认只发送本轮问题文字，包括在本机识别的语音转写。每次请求独立，纯文字回答不会新建标记。更改连接或分享选项后需重新启用。
- **连接并附图** 在首页或选窗口时启用。每次你按回车、点提问或松开说话键提交问题时，附上所选游戏的一帧。仅连接窗口不会发送。停止、重新选窗口、定格、换模型或退出会结束这次授权。点 **仅文字** 可保持默认范围。
- **每次提问附上当前画面一帧** 会发送一张当前预览的完整 JPEG，切换窗口或打开截图后仍然生效。请先检查画面中的聊天、姓名等隐私。网关明确标为不支持图片的模型无法勾选。没有画面时只发文字。附图模式遇到空白画面或「刚才」「上一幕」「之前的」等回看问题时会在本机提示，整条问题不发送。
- 请求不附带录音、连续视频、窗口标题、攻略、存档或选框。接话时可能附上鲸鲸刚刚的开场白。只有勾选本次分享后，才会附上匹配的游戏状态或相关记忆。回答旁会标明实际使用的来源。**切回本机** 会清除本次密钥，退出后连接设置不保留。
- **本机网关可以把请求转给上游服务。** 测试和提问都可能消耗账号额度或产生费用。程序请求中设置 `store=false`，网关与服务方仍可能按其政策记录内容。取消无法撤回已送达的请求。

附图模式下，如果游戏窗口已最小化、不可见或画面过期，寻迹会停止本次发送。可恢复游戏，或手动打开允许分享的静态截图再提问。

使用 `GameAgent.Next.exe --workbuddy` 可在本次启动时选用网关列出的 `workbuddy/auto`，不自动附图。找不到模型时仍在本机问答。`--offline` 优先。只给一次问题附图时，在主页勾选「本次文字提问附上当前一帧」，仅作用于这次输入框提交。按语音键、定格或打开窗口不会触发这项单次授权。

一次真实接入检查中，WorkBuddy 返回了自绘练习图的信标位置。Codex 的模型目录可读，实际请求遇到 HTTP 502，网关到上游的连接被中断。目录可见不代表模型必然可用。请在网络恢复后用「测试文字连接」复核。应用不会为了重试而把画面转给另一个供应商。

## 本地视觉与离线语音

在「模型与语音」选择模型根目录。已有完整目录时可直接预热，也可以先在联网电脑上点击「安装视觉模型」或「安装语音模型」，再把已安装的文件夹复制到离线电脑。两个模块可分开安装。安装两项需下载约 3.03 GB，建议预留 5 GB 空间。中断后再次安装会尝试续传，服务器不支持续传时会重新下载该文件。

## 目录结构

命令行也可使用 `GameAgent.Next.exe --models "D:\GameAgent\models"`。选择包含以下项目的上级目录，保留原名。

```text
models/
  Qwen3VL-4B-Instruct-Q4_K_M.gguf
  mmproj-Qwen3VL-4B-Instruct-Q8_0.gguf
  llama-b13368/
    llama-server.exe
    llama-server-impl.dll
    …其余经筛选的运行库和许可证
  vosk-model-small-cn-0.22/
    am/
    conf/
    graph/
    ivector/
    README
```

移动已经安装好的模型时，整个复制上述两个目录和两个 GGUF 即可。也可以把下表的原始文件放进模型根目录，再点相应安装按钮。文件完整时安装器会从本地验证、解压，ZIP 可以保留用于修复。手工解压完整的 llama.cpp 压缩包会多出未使用的工具，导致完整性校验失败，请用安装按钮来提取。修复时原有异常目录会保留为 `.backup-…`。

## 下载与校验

| 原始文件 | 字节数 | SHA-256 |
| --- | ---: | --- |
| [Qwen3VL-4B-Instruct-Q4_K_M.gguf](https://modelscope.cn/models/Qwen/Qwen3-VL-4B-Instruct-GGUF/resolve/master/Qwen3VL-4B-Instruct-Q4_K_M.gguf) | 2497281664 | `66358cb18bb6b3b1b6675aa412c7a88ef01d228f481184d13668e5201c730a0a` |
| [mmproj-Qwen3VL-4B-Instruct-Q8_0.gguf](https://modelscope.cn/models/Qwen/Qwen3-VL-4B-Instruct-GGUF/resolve/master/mmproj-Qwen3VL-4B-Instruct-Q8_0.gguf) | 453974304 | `30ba2c7dd3127a4561b6cba9d13d0f711c91bdb38742e2f56d73c8cb596bd06d` |
| [llama-b13368-bin-win-vulkan-x64.zip](https://github.com/ggml-org/llama.cpp/releases/tag/b13368) | 30696248 | `77549767d85ad0fa04d8c5823394baad7b24ee032e2f444b065c65d51e125a07` |
| [vosk-model-small-cn-0.22.zip](https://alphacephei.com/vosk/models) | 43898754 | `3af8b0e7e0f835ae9d414ce5df580237a3cfb08d586c9fbbb0f7ff29ad5b14ba` |

Qwen 优先使用[官方魔搭仓库](https://modelscope.cn/models/Qwen/Qwen3-VL-4B-Instruct-GGUF/files)，备选为 [Hugging Face 官方仓库](https://huggingface.co/Qwen/Qwen3-VL-4B-Instruct-GGUF/tree/1cd86afb9a95c410a6038ab3b40d8b578c892266)和 HF Mirror。llama.cpp 使用 GitHub 发布清单里的摘要。Vosk 优先用 Alpha Cephei，备选为 [SymptomTech 的 GitHub 镜像](https://github.com/SymptomTech/notepad-assets/releases/tag/v1.0)。Vosk ZIP 的 SHA-256 由该镜像与 [LocalStack 备份](https://huggingface.co/localstack/vosk-models/blob/main/vosk-model-small-cn-0.22.zip)交叉核对。所有来源都需要通过固定摘要检查，失败的文件不会启用。

## 本地运行和隐私

- 打开程序不会自动启动视觉推理或麦克风。预热或第一次视觉提问时校验文件并启动独立的 llama-server。图像与问题经 `127.0.0.1` 的随机端口传输。不使用系统代理，不跟随重定向。启动时检查随机鉴权密钥和本次服务的模型别名。关闭应用或释放显存会结束服务。Windows 作业对象限制为单个子进程，父进程退出时回收服务。未设置操作系统级的网络隔离。
- 视觉服务使用本地文件和 `--offline`，关闭网页界面、工具代理、日志和提示缓存。每次只提交一张 JPEG、问题和本地上下文。最多使用 1024 个图像 token，文字资料保留前 2400 个字符。模型只返回中文文本和至多一个物体框。定位不可靠时可能漏标或误标，细字看不清时建议换成局部截图。
- 默认尝试第一块 Vulkan 设备，启动失败时再尝试 CPU。游戏也在使用显存时，预热或生成可能变慢。可以释放显存后重试。驱动不可用、内存不足和运行库缺失仍可能导致启动失败。
- 按住语音键时使用 Windows 默认输入设备，最多录制 30 秒、16 kHz、16 位单声道。每 50 毫秒将音频放入内存队列，由 Vosk 在后台流式识别。松开后处理剩余内容，取消时丢弃。中途识别的文字可能修正，最终文字以松开后的结果为准。队列超过 120 块时会停止录音并报错。无文字时检查 Windows 麦克风权限和默认输入设备。Vosk 原生库按 Windows 当前系统代码页读取目录名，路径无法识别时可换用纯英文目录。

## 本地模型验证

常规测试使用模拟下载，不启动设备。要运行真实离线验证，需预装以上模型及 Windows 中文语音包，再从仓库根目录执行以下命令。测试通过 Windows 自带中文语音合成样本，生成一张几何图，既不打开麦克风也不读取桌面。

```powershell
$env:GA_TEST_MODELS = 'D:\GameAgent\models'
dotnet test tests/Inference.Tests/Inference.Tests.csproj -c Release --logger "console;verbosity=detailed"
```

本机首次 Release 测试使用 i7-12700H、RTX 4060 Laptop 8 GB。启动含模型校验用时 11.38 秒，首答用时 4.62 秒，第二答用时 0.72 秒。期间整卡显存占用从约 975 MiB 升至 4697 MiB。640 × 384 合成图中，红色矩形的真实归一化左上角与宽高为 `[0.625, 0.25, 0.25, 0.25]`，模型给出 `[0.60, 0.23, 0.28, 0.27]`。询问图中不存在的绿色圆形时没有给框。Windows 慧慧合成的 2.625 秒音频分块送入流式通道，在结束前返回“红色”，最后准确识别“红色的按钮在哪里”，静音和取消均返回空字符串。以上是合成样本的单次结果，未测试真实麦克风或游戏负载。
