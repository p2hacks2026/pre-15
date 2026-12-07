# 日本語音声認識ライブラリの技術選定と動作検証

対応Issue: [#25](https://github.com/p2hacks2026/pre-15/issues/25)  
検証日: 2026年12月6〜7日  
環境: Unity 6000.3.10f1 / Windows x64 Editor / ソロプレイ検証

## 1. 結論

本番の音声認識には **Vosk 0.3.45 + 日本語小型モデル + キーワード限定の常時認識 + 無音0.3秒での早期確定** を採用する方針とする。Whisperは本番の採用対象外。比較の再現性のため、本Issueの検証コード・パッケージは残す。

模擬会話では意図した発動10回に対して発動候補9件、平均推定確定遅延0.431秒を記録した。ただし発言との厳密な対応・誤発動率は未確定で、全件が0.5秒以内ではない。常時認識のFPS低下率、依存DLLの配布条件も未確認。配布・本番接続前に残課題を確認する。

本Issueは技術選定と独立した動作検証に限る。能力発動（#29）との接続、正式なパッション計算式、感情・意図の推定、Vivox、通信同期は含まない。

## 2. 技術比較

| 項目 | whisper.unity | Vosk |
| --- | --- | --- |
| バージョン | 1.4.0（whisper.cpp v1.7.5） | 0.3.45 |
| 導入方法 | Unity Package ManagerのGit URL | Windows x64 DLLを配置、C#のP/Invoke |
| 日本語モデル | ggml-tiny.bin（多言語版、約75 MiB） | vosk-model-small-ja-0.22（ZIP約48 MB） |
| 認識方式 | 今回は発話区間を切り出してバッチ推論 | PCMを連続入力するストリーミング認識 |
| 語彙制限 | 今回は使用しない | 動的グラフ対応モデルで可能 |
| 動作確認済みOS | Windows x64 Editor | Windows x64 Editor |
| 他OS | 上流はmacOS、Linux、iOS、Android等に対応 | 上流は他OSにも対応するが、本検証のDLL・コードはWindows x64のみ |
| 費用 | ローカル推論、従量API料金なし | 同左 |
| 上流ライセンス | MIT（whisper.unity、whisper.cpp、Whisperコード・重み） | Apache-2.0（Vosk API、日本語モデル） |

上記は上流の公表条件。Windows同梱バイナリの再配布条件は第8節参照。

## 3. 検証実装

検証フォルダ: `Assets/_Sandbox/SpeechRecognitionTest/`

| ファイル | 役割 |
| --- | --- |
| SpeechRecognitionTest.unity | 検証専用シーン |
| MicrophoneCapture.cs | 約20ms単位の共有マイクPCM取得、切断時の再取得 |
| VoiceVolumeAnalyzer.cs | RMS・ピーク音量のリアルタイム表示 |
| WhisperRecognitionTest.cs | Whisperの単独認識検証 |
| VoskRecognitionTest.cs | Vosk自由認識、音量と単語時刻の対応付け、PCM変換 |
| SpeechRecognitionBenchmark.cs | 同一録音を再生する比較ツール |
| ContinuousSpeechRecognitionTest.cs | 常時認識、キーワード区間の音量判定、履歴・CSV出力 |
| Plugins/x86_64/ | Vosk Windows x64配布物 |

マイク実測は48,000 Hz・モノラル。認識には16,000 HzモノラルPCMへ変換した音声を使用し、音量は元波形から計算する。RMS = sqrt(平均(x²))、ピーク = max(abs(x))、dBFS = 20 log10(振幅)（表示下限-80 dBFS）。dB SPLではなく端末に依存する相対的な入力レベルである。

常時認識ではVoskの確定した単語列からキーワードを最長一致で抽出し、単語開始・終了時刻に対応する約20msの音量履歴でRMSを算出する。候補は「来るなー」「死にたくない」「おすわり」と表記揺れ。限定認識には未知語 [unk] を含む。未知語をまたいだ連結、単語時刻不足、停止時の強制確定では発動候補としない。部分結果で発動しない。処理キュー満杯や入力不連続時は不完全なセッションとして扱う。

## 4. 同一録音による比較

### 4.1 Whisper / Vosk自由認識

Normal 32試行（来るなー12、死にたくない10、おすわり10）。同じ4秒録音、CPU、発話閾値-35 dBFS、無音0.3秒。モデル読み込み時間を除外。初期DLL読み込みエラーと予備試行を集計外とした。

| 指標 | Whisper | Vosk自由 |
| --- | ---: | ---: |
| 来るなー | 0/12 | 0/12 |
| 死にたくない | 8/10 | 10/10 |
| おすわり | 5/10 | 3/10 |
| 当時の正解判定 correct | 13/32 (40.6%) | 13/32 (40.6%) |
| 平均推定確定遅延 | 1.862秒 (30件) | 1.315秒 (25件) |
| 平均FPS低下率（各CSV初回除外、29件） | 17.0% | 5.2% |

当時の correct は限定的な表記揺れを許容するが「くるなぁ」等は不正解。後続の command_correct とは採点基準が異なる。Voskは短い推定遅延と小さい平均FPS低下率を示したため次段階の候補とした。Whisperのバッチ推論時間とVoskの累積処理時間は意味が異なる。FPSは予備的評価。

### 4.2 Vosk自由 / 限定認識

44試行（Normal 29、対象外発言10、Silence 5）。予備試行1件を除外。

| 指標 | 自由 | 限定 |
| --- | ---: | ---: |
| 来るなー | 7/9 | 9/9 |
| 死にたくない | 10/10 | 10/10 |
| おすわり | 3/10 | 9/10 |
| command_correct | 20/29 (69.0%) | 28/29 (96.6%) |
| 平均累積認識処理時間（Normal 29件） | 2.395秒 | 0.170秒 |
| 平均推定確定遅延（共通13件） | 1.284秒 | 0.855秒 |
| 対象外発言の誤発動 | 0/10 | 0/10 |
| 無音時の誤発動 | 0/5 | 0/5 |
| 無音時の文字列出力 | 3/5 | 0/5 |

command_correct は表記揺れを許容し録音末尾の強制確定も含む。遅延は両方式が正解かつ非負の推定値がある共通13件。累積処理時間は92.9%短縮したが、確定遅延は目標0.5秒を超えた。待機時FPS変動のためこの比較の低下率は保留。

### 4.3 終了判定比較

24試行（Normal 14、対象外発言5、Silence 5）。予備試行1件を除外。Vosk限定認識で標準終了判定と、RMSが閾値未満の状態を0.3秒または0.2秒観測した場合の早期確定を比較。標準判定が先ならそちらを使用する。

| 指標 | 標準 | 0.3秒 | 0.2秒 |
| --- | ---: | ---: | ---: |
| endpoint_command_correct | 14/14 | 13/14 | 14/14 |
| 平均推定確定遅延（共通11件） | 0.903秒 | 0.312秒 | 0.212秒 |
| 対象外発言の誤発動 | 0/5 | 0/5 | 0/5 |
| 無音時の文字列出力 | 0/5 | 0/5 | 0/5 |
| 平均FPS低下率（24件、参考） | -2.0% | -1.7% | -2.2% |

endpoint_command_correct は録音末尾での強制確定を除く。遅延は3方式すべてが成功し非負の推定値がある共通11件。発話終了推定不能1件と負の遅延1試行があり、途中確定または時刻推定誤差の可能性がある。各方式で10%以上のFPS低下も発生。短い単独発話では0.2秒方式が有力だった。

第4節の遅延は同一録音の実時間再生による推定であり、ゲームの入力から能力発動までの実測ではない。

## 5. 常時認識の模擬会話比較

22行の台本に、強い声で発動を意図する10回（来るなー4、死にたくない3、おすわり3）、普通の会話、小声、対象外の大声、文章内キーワード、早口、連続発話を混ぜ、最後にキーボード操作音と無音を入れる指示をした。同じ台本を方式ごとに読み直したため、波形は同一ではない。発話閾値-35 dBFS、パッション閾値-22 dBFS。

| 指標 | 自由0.2秒 | 限定0.2秒 | 限定0.3秒 |
| --- | ---: | ---: | ---: |
| セッション長 | 78.96秒 | 93.60秒 | 82.98秒 |
| 来るなー 発動候補数/期待数 | 1/4 | 3/4 | 3/4 |
| 死にたくない | 3/3 | 1/3 | 3/3 |
| おすわり | 0/3 | 3/3 | 3/3 |
| 発動候補数/期待数（暫定） | 4/10 (40%) | 7/10 (70%) | 9/10 (90%) |
| 声量不足判定 | 1件 | 3件 | 6件 |
| 発動候補の平均推定遅延 | 0.406秒 | 0.197秒 | 0.431秒 |
| 発動候補の0.5秒以内の確定 | 3/4 | 7/7 | 7/9 |
| 最大推定遅延 | 0.604秒 | 0.317秒 | 1.242秒 |
| 常時認識中の平均FPS | 215.8 | 222.4 | 222.1 |
| 待機時FPS | 56.5 | 19.0 | 24.5 |
| セッション結果 | complete | complete | complete |

限定0.3秒では0.2秒より候補が多く、特に「死にたくない」が改善したため、模擬会話の結果を優先して0.3秒を採用候補とした。台本番号・音声・個々の意図が記録されていないため、この比率は厳密な認識率・再現率・適合率ではない。誤発動と検出漏れの厳密な対応は未確認。他の話者や自由会話全般への一般化はできない。遅延は単語終了時刻とPCM取得・確定時刻から推定した値であり、連続発話では後続の発話終了まで待つ場合がある。FPSは待機基準が不安定で、低下率を判定できない。

### 音量

| 測定区分 | RMS範囲 |
| --- | --- |
| Silence（終了判定比較、5回の4秒録音） | -44.59〜-41.50 dBFS |
| Normal（終了判定比較14回の推定発話区間） | -28.17〜-20.20 dBFS |
| 模擬会話・限定0.3秒の声量不足6件 | -35.28〜-26.52 dBFS |
| 模擬会話・限定0.3秒の発動候補9件 | -17.43〜-14.03 dBFS |

後2行は判定で分類した値で、独立した小声・大声の正解ラベルではない。今回の入力では-22 dBFSで分かれたが、端末ごとの校正が必要。マイク距離・ゲインを変えた定量試験、個別のKeyboard/Game sound条件、複数話者は未実施。

## 6. 目標への到達状況

| 目標 | 結果 |
| --- | --- |
| 短い発話の認識成功率90%以上 | 限定認識28/29 (96.6%、強制確定含む)。0.3秒の終了判定比較13/14 (92.9%) |
| 発話終了から確定0.5秒以内 | 模擬会話平均0.431秒、7/9件が0.5秒以内。全件達成ではない |
| FPS低下10%以内 | 常時認識の低下率は未判定 |
| 無音時の誤認識を極力ゼロ | 限定認識の無音5試行は文字列出力・誤発動なし。環境全般は未保証 |

本番担当には暫定構成と残課題を共有する。パッション閾値-22 dBFSは検証値であり、正式なゲーム仕様ではない。

## 7. 導入・再現手順

### 準備

1. 作業ブランチ `docs/25-speech-recognition-evaluation` を最新化し、Unity 6000.3.10f1で開く。Windowsでマイクアクセスを許可する。
2. プロジェクト直下に `Library/SpeechRecognitionModels/` を作成。[日本語モデルZIP](https://alphacephei.com/vosk/models/vosk-model-small-ja-0.22.zip) を展開し、`Library/SpeechRecognitionModels/vosk-model-small-ja-0.22/` の直下に am、conf、graph等があるように配置する。限定認識には graph/HCLr.fst、graph/Gr.fst と辞書内の [unk] が必要。
3. DLLは作業ブランチに登録済み。再導入時は [vosk-win64-0.3.45.zip](https://github.com/alphacep/vosk-api/releases/download/v0.3.45/vosk-win64-0.3.45.zip) の libvosk.dll、libgcc_s_seh-1.dll、libstdc++-6.dll、libwinpthread-1.dll を `Assets/_Sandbox/SpeechRecognitionTest/Plugins/x86_64/` に配置。Plugin Import設定をWindows x64 Editor/Player向けに確認し、必要に応じUnityを再起動する。DLLの配布条件は第8節参照。
4. Whisperも比較する場合は既存の Packages/manifest.json の whisper.unity 1.4.0 をPackage Managerで解決し、[多言語版ggml-tiny.bin](https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-tiny.bin) を `Library/SpeechRecognitionModels/ggml-tiny.bin` に配置。Vosk単独認識にWhisperモデルは不要だが、比較コードのコンパイルにはパッケージが必要。

LibraryはGit管理外。キャッシュ削除時にはモデルを再取得する。モデル・認識CSV・音声はコミットしない。

### 常時認識

1. `Assets/_Sandbox/SpeechRecognitionTest/SpeechRecognitionTest.unity` を開く。
2. Hierarchyの SpeechRecognitionTest で Microphone Capture、Voice Volume Analyzer、Continuous Speech Recognition Test を有効、Speech Recognition Benchmarkを無効とする。常時認識は他の認識ツールと同時に動かさない。
3. Inspector: Is Keyword Mode ON、Voice Threshold Dbfs -35、Passion Threshold Dbfs -22、End Silence Seconds 0.3。コミット0140825でこのシーン設定と新規.metaの登録を確認済み。
4. GameビューにフォーカスしてPlay。モデル読み込み後の Listening - speak freely を確認する。
5. 普通の会話、小声・強い声のキーワード、文章中のキーワード、対象外の大声、連続発話、無音を試す。candidate / low_volume の履歴を確認する。
6. Stop & save CSV → Session saved。Copy CSV path またはConsoleで `Library/SpeechRecognitionBenchmark/Continuous_*.csv` を取得し、session_endのdetails=completeを確認する。
7. 条件を変える場合は停止後に設定を変え、待機FPS取得後にStart session。

### 比較ベンチマーク

常時認識を無効にしSpeech Recognition Benchmarkを有効にする。Compare Vosk endpoint timings ONで標準/0.3秒/0.2秒を比較。OFFでVosk自由/限定、Compare Whisper instead of Vosk keywordをONにすればVosk自由/Whisperを比較。Voice threshold -35 dBFS、条件・フレーズを選びRecord one trial - speak immediatelyを押す。Results_*.csvが生成される。

## 8. ライセンス・残課題

ライセンス原文、再配布条件、依存DLLの照合記録、対応ソースの入手案内は [ThirdPartyLicenses/README.md](../ThirdPartyLicenses/README.md) に集約した。Vosk 0.3.45の公式ZIPとGitHubの6ファイルをGit blob SHA-1で照合し一致を確認した。依存DLLもDebian配布物とSHA-256で一致し、GCCランタイムは10.2.1-6+24.2、Winpthreadsは8.0.0-1と特定できた。

Voskと独立したゲームコードをGPLにする必要は原則ないが、GCCランタイムDLL自体の再配布にはGPLv3の対応ソース提供等の条件がある。ライセンス文書を追加しただけで完全準拠とは判断しない。指定ソース9ファイルの公式URL・公開チェックサムを確認し、[一括取得・照合スクリプト](../ThirdPartyLicenses/DownloadCorrespondingSource.ps1) を追加した。2026-12-07に作業者PCで9ファイルの実取得・MD5および.dsc記載のSHA-256・サイズ照合、ソースZIPの生成に成功したことを実行画面で確認した。PGP署名検証・再ビルドは未実施。配布期間中のソースへの無償アクセス確保が残る。公式Windowsビルドの未固定依存物については [上流Issue #2066](https://github.com/alphacep/vosk-api/issues/2066#issuecomment-5735836855) でメンテナーが来歴情報を保持していない旨を回答しており、正確な依存コミットは未特定。配布時の表示・追加条件を確認し、完全な来歴確定が必要なら依存物固定の再ビルド・再検証を行う。完成版にはライセンス文書を実際に同梱する。libvosk.lib・vosk_api.hはP/Invoke実行には不要だが、整理は作業者と相談する。

既存のlibvosk.dll.metaではAny Platformが有効で、Windows以外・Win32の欄も有効。マージ前に4つの実行DLLのPlugin Import設定をWindows x64限定とし、対象外への誤同梱を防ぐ。

PR前の確認事項:
- 最新mainを取り込み、保存済みの検証シーンを開きConsoleコンパイルエラー・参照切れ・常時認識の動作を確認。
- [ライセンス文書](../ThirdPartyLicenses/README.md) の未完了事項とPlugin Import設定を確認。
- 同じGameビューのフォーカス・画面設定で待機/認識時FPSを再測定、または未判定として扱うことを合意。
- マイク距離・ゲイン、複数話者、実際の意図と誤発動の対応等の未確認を後続担当へ共有。

## 9. 集計元

2026年12月7日の提出CSVを再集計。原データはローカルログでGit管理しない。

| 比較 | CSVのファイル名（時刻部分） |
| --- | --- |
| Whisper / Vosk | Results_20261207_135116_980_5bec154a、135447_789_63983774、135726_873_ab659e91 |
| 自由 / 限定 | Results_20261207_141308_622_b72fe3de |
| 終了判定 | Results_20261207_145323_194_ae3585bf |
| 常時認識 | Continuous_20261207_151758_883_02e334fe、152105_087_d3f2672c、152420_328_d09a68f2 |

欠損は0で補完せず、記録のある値を集計する。予備試行とエラーは主比較から除外した。常時認識の候補数/期待数は厳密な正解率ではない。
