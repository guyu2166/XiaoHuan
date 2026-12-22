# 离线口令引擎

主程序使用 64 位 .NET Framework，编译时定义 `SHERPA`，引用 `assets/sherpa-onnx.dll`，同时编译本目录的 `WakeListener.cs` 和 `../src/ChinesePhones.cs`。资源打包和本机校验由主程序的 `EngineBundle.cs` 处理。

程序通过 Windows waveIn 读取选定麦克风。每帧是 80 毫秒的 16 kHz 单声道 PCM。引擎只在内存中处理音频，输出命中的唤醒词和音量。它不保存音频或上传音频。语音通话开始后，通话应用自行处理麦克风。

默认词表在 `assets/model/keywords.txt`。A 和 B 对应语音聊天和语音输入。C 和 D 分别对应打开 Dot 的主要口令和备用口令。备用口令可以留空。IGNORE 开头的是排除项。程序会按需要把发音符号和操作标记临时写入模型目录，加载后即删除。

波形显示原始电平。送入模型前，程序会按近期峰值给较弱的输入增加最多 12 倍的增益。点击「开始校准」后，程序会在内存中采集最多 3 秒语音，使用同一套本地模型解码发音符号，校验长度、词表和口令冲突。保存后，校准读音作为对应口令的一个额外变体加入词表。校准不会更新模型权重。

词典中有的英语单词按单词读。不在词典里的 1 至 6 个字母按缩写读。想强制拼读字母可用空格分隔。阿拉伯数字按单个英文数字读。汉字使用常用读音，遇到多音字时可尝试同音字。请选发音差异明显的短语。

## 来源与许可

- [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx/tree/v2.0.4) 2.0.4，Apache-2.0。使用 NuGet 的 [托管组件](https://www.nuget.org/packages/org.k2fsa.sherpa.onnx/2.0.4) 中的 `lib/net45` 和 [Windows x64 运行库](https://www.nuget.org/packages/org.k2fsa.sherpa.onnx.runtime.win-x64/2.0.4) 中的 `runtimes/win-x64/native`。
- [中英双语关键词模型](https://k2-fsa.github.io/sherpa/onnx/kws/pretrained_models/) 使用 [zh-en-3M-2025-12-20 发布包](https://github.com/k2-fsa/sherpa-onnx/releases/download/kws-models/sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20.tar.bz2) 中 chunk-16 的 int8 encoder、int8 joiner、decoder 与 tokens.txt。发布包 SHA-256 为 `68447f4fbc67e70eee3a93961f36e81e98f47aef73ce7e7ca00885c6cd3616a6`。[项目维护者说明模型为 Apache-2.0](https://github.com/k2-fsa/sherpa-onnx/issues/3802#issuecomment-6415898531)，[涵盖整个模型目录](https://github.com/k2-fsa/sherpa-onnx/issues/3802#issuecomment-7663255872)。
- [ONNX Runtime](https://github.com/microsoft/onnxruntime/tree/v1.28.2) 1.28.2 由上述 NuGet 运行库提供。MIT 许可和第三方声明见 `assets/licenses`。
- [CMUdict](https://github.com/cmusphinx/cmudict) 英文发音词典。将 `cmudict.dict` 中键为纯英文字母、发音符号受模型支持的条目转换成大写词条，保留每个词的主发音，去除注释并按词排序。共 117,493 项。源文件 SHA-256 为 `81917843c7f44ce2b094ac63873c2c7a4cf802040792c455ba3ca406891c3d22`，许可文件为 `assets/licenses/cmudict-LICENSE.txt`。
- [pypinyin](https://github.com/mozillazg/python-pinyin) 0.55.0 提供中文词典数据。许可见 `assets/licenses/pypinyin-LICENSE.txt`。

## 合成音频回归测试

`../tests/SpeechTests.cs` 使用 Windows 自带的英语和普通话合成音色。它逐帧输入内存中的音频，不打开麦克风、不播放声音，也不发送快捷键。合成结果仅用于检查三项功能和四个默认唤醒词的映射、漏报与误报，实际表现取决于麦克风、口音与环境。运行时需要与正式应用相同的模型和 DLL，另需引用 Windows 的 `System.Speech.dll`。
