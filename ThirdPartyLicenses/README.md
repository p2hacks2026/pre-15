# Third-party software licenses — speech recognition (Issue #25)

このフォルダは、音声認識の検証で再配布する第三者のソフトウェアのためのライセンス・著作権表示・対応ソースの案内である。ゲーム独自コードのライセンスを指定するものではない。対象は Vosk 0.3.45 Windows x64 の同梱ファイル。最終ゲーム配布物の全依存関係を網羅したものではない。

確認日: 2026-12-07  
対象: `Assets/_Sandbox/SpeechRecognitionTest/Plugins/x86_64/`  
上流配布元: Alpha Cephei Inc. — [Vosk 0.3.45](https://github.com/alphacep/vosk-api/releases/tag/v0.3.45) / [Windows x64 ZIP](https://github.com/alphacep/vosk-api/releases/download/v0.3.45/vosk-win64-0.3.45.zip)

## 1. 配布条件と文書構成

- Apache 2.0 第2条・第4条: ソース・バイナリの再配布を許諾。ライセンス文を受領者へ渡し、該当する著作権表示・NOTICEを保持する。改変時はその旨を明示する。
- GPLv3 第4〜6条: GCCランタイムDLL自身について、GPL原文・適用される例外・著作権表示を維持し、バイナリに対応するソースを取得できるようにする。
- GCC Runtime Library Exception 3.1 第1条: 対象ランタイムと独立したモジュールとの結合物について、適格なコンパイル処理等の条件を満たす場合は独立モジュールのライセンスを選択できる。DLL自身のGPL義務がなくなるわけではない。
- MIT/BSD等: 元の著作権表示、許諾条件、免責条項を保持する。

作成方法は [ASFのAssembling LICENSE and NOTICE files](https://infra.apache.org/licensing-howto.html)（特にBundling、Dependencies of dependencies、Binary distributions）、[Apache License 2.0](https://www.apache.org/licenses/LICENSE-2.0)、[FSF GPLv3 第6条](https://www.gnu.org/licenses/gpl-3.0.html#section6)、[FSF GPL FAQのソース・バイナリ別サイト配布](https://www.gnu.org/licenses/gpl-faq.html#SourceAndBinaryOnDifferentSites)、[GCC Runtime Library Exception FAQ](https://www.gnu.org/licenses/gcc-exception-3.1-faq.html)に基づく。ASFのプロジェクト向け方針は参考とし、本プロジェクトがASF製品であるとの表示はしない。ライセンス原文は日本語に置き換えず、上流から取得した英語原文を保持する。配布していないライブラリと区別し、最終配布物の内容に合わせて見直す。

## 2. Git管理中のバイナリとライセンス

以下の6ファイルは作業者提供の公式ZIPとGitHubのGit blob SHA-1を照合し、すべて一致した。P2hacksでバイナリを改変していない。さらに依存DLL3本を作業者提供のDebianパッケージから抽出し、SHA-256で一致を確認した。

| ファイル | ライセンス / 対応版 | 同梱する原文 |
| --- | --- | --- |
| libvosk.dll | Vosk 0.3.45 Apache-2.0。静的リンク依存物は第4節 | [Apache-2.0.txt](Apache-2.0.txt)、第4節の各文書 |
| libvosk.lib | 同配布物のインポートライブラリ。実行時は不要 | 同上 |
| vosk_api.h | Copyright 2020-2021 Alpha Cephei Inc.; Apache-2.0 | [Apache-2.0.txt](Apache-2.0.txt)（ヘッダ内の原表示も保持） |
| libgcc_s_seh-1.dll | Debian gcc-mingw-w64-x86-64-posix-runtime 10.2.1-6+24.2; GPL-3.0-or-later WITH GCC-exception-3.1 | [GPL-3.0.txt](GPL-3.0.txt)、[GCC-Runtime-Library-Exception-3.1.txt](GCC-Runtime-Library-Exception-3.1.txt)、第3節の対応ソース |
| libstdc++-6.dll | 同パッケージ・同版; GPL-3.0-or-later WITH GCC-exception-3.1 | 同上 |
| libwinpthread-1.dll | Debian mingw-w64-x86-64-dev 8.0.0-1; MIT/Expat、BSD系ほか（元ファイルの個別条件を優先） | [Winpthreads.txt](Winpthreads.txt)、[Winpthreads-dll-math.txt](Winpthreads-dll-math.txt)、[MinGW-w64-runtime.txt](MinGW-w64-runtime.txt) |

GCCランタイムの著作権者は Free Software Foundation, Inc. 等、MinGW-w64/Winpthreadsは mingw-w64 project、Lockless Inc.、その他各ソースの著作権者。個別の表示は対応ソースおよび原文で保持する。Winpthreadsについては Debian パッケージ内 `/usr/share/doc/mingw-w64-x86-64-dev/copyright` の winpthreads 各パスも確認済み。テストソースに適用されるライセンスを実行DLL全体のライセンスと混同しないこと。

### 照合記録（SHA-256）

| ファイル | SHA-256 |
| --- | --- |
| libvosk.dll | `9331c2f6a32cf77141af27c9750e79532718f51bbc2e3cea3c60f14ca4251e4e` |
| libvosk.lib | `0b6786736e2325206be536a1182bc83791b51902fa8c05f6eb43a891532c6ed5` |
| vosk_api.h | `4c96a346cb233c0dd2f9e84aa0d1e54bad05d738e14545f0f0227a1ee94f4261` |
| libgcc_s_seh-1.dll | `201bf8a54ebb490f93ea4beb20740a483bf67036b90b5720f32d0c746a72d1e9` |
| libstdc++-6.dll | `a1d96a848a567d7657e152cfe92e2fd62da412968cc11ec8bdb04bf20ebc5747` |
| libwinpthread-1.dll | `92caeb8a4ea281c674003462a233f3b445b685b0a6f93eb11254feda2dda9cde` |

照合元: `vosk-win64-0.3.45.zip`、`gcc-mingw-w64-x86-64-posix-runtime_10.2.1-6+24.2_amd64.deb`、`mingw-w64-x86-64-dev_8.0.0-1_all.deb`。DebianパッケージのcontrolのVersion/Sourceと一致を確認。PEのインポートテーブルも確認し、libvosk.dllは3本の依存DLLとWindowsシステムDLLを参照していた。

## 3. 対応ソースコードの入手方法

GCC系DLLの提供についてGPLv3第6条(d)のネットワーク配布を想定する。以下の指定バージョンのソースパッケージ（上流ソース、Debianパッチ、ビルド規則）を無償で取得できるようにする。最新版で代替しない。

| ソースパッケージ | 正確な版 | ダウンロード案内 |
| --- | --- | --- |
| gcc-10 | 10.2.1-6 | [Debian source package](https://packages.debian.org/source/bullseye/gcc-10) |
| gcc-mingw-w64 | 24.2 | [Debian source package](https://packages.debian.org/source/bullseye/gcc-mingw-w64) |
| mingw-w64 | 8.0.0-1 | [Debian source package](https://packages.debian.org/source/bullseye/mingw-w64) |

gcc-mingw-w64 24.2のビルドはgcc-10-sourceを利用する。GCCランタイムの対応ソースはgcc-10とgcc-mingw-w64の両方を案内する。MinGW-w64も併せて案内する。各ページのDownload欄から以下をすべて取得する（リンク先の配布版とチェックサムを確認）。

| 配布ディレクトリ | ファイル名 |
| --- | --- |
| [gcc-10](https://deb.debian.org/debian/pool/main/g/gcc-10/) | gcc-10_10.2.1-6.dsc、gcc-10_10.2.1.orig.tar.xz、gcc-10_10.2.1-6.debian.tar.xz |
| [gcc-mingw-w64](https://deb.debian.org/debian/pool/main/g/gcc-mingw-w64/) | gcc-mingw-w64_24.2.dsc、gcc-mingw-w64_24.2.tar.xz |
| [mingw-w64](https://deb.debian.org/debian/pool/main/m/mingw-w64/) | mingw-w64_8.0.0-1.dsc、mingw-w64_8.0.0.orig.tar.bz2、mingw-w64_8.0.0.orig.tar.bz2.asc、mingw-w64_8.0.0-1.debian.tar.xz |

Debian環境では各.dscと対応するアーカイブを同じディレクトリに置き、dpkg-source -x で展開してソース・パッチ・debian/rules等を取得できる。展開・再ビルドは未実施。GPL第6条(d)の要件を満たすためには、配布者が実際に全対応ソースを無償で取得可能であることを確認し、バイナリの配布を続ける間、同等のアクセスを維持する必要がある。第三者のサイトを案内するだけで責任が免除されるわけではない。リンクが失効したら同一版のアーカイブをDebian Snapshot等から確保し、配布者の管理する場所で無償提供する。検証時点ではDebian公式ページ上で上記版・ファイル一覧と公開チェックサムを確認したが、ソースアーカイブ本体の一括取得・再ビルドは通信制約により未実施。配布前に実際の取得を確認すること。

## 4. libvosk.dll の静的リンク依存物

[Vosk Windowsビルド設定](https://github.com/alphacep/vosk-api/blob/v0.3.45/travis/Dockerfile.win)、[配布物作成スクリプト](https://github.com/alphacep/vosk-api/blob/v0.3.45/travis/build-wheels-win.sh)、[Makefile](https://github.com/alphacep/vosk-api/blob/v0.3.45/src/Makefile)を確認。Makefileは標準構成でKaldi、OpenFst、OpenBLAS、CLAPACKのBLAS/LAPACK・libf2cを静的リンクする。WindowsツールチェーンのCRTも含まれ得るため、その通知も保存する。

| コンポーネント | ビルド設定から確認できた版・ライセンス | 原文 |
| --- | --- | --- |
| Kaldi | alphacep/kaldi vosk-androidブランチ; Apache-2.0 | [Kaldi.txt](Kaldi.txt)、[Apache-2.0.txt](Apache-2.0.txt) |
| OpenFst | alphacep/openfst（コミット未固定、Kaldi設定のfst-version=1.8.0）; Apache-2.0 | [OpenFst.txt](OpenFst.txt)、[Apache-2.0.txt](Apache-2.0.txt) |
| OpenBLAS | v0.3.20; BSD-3-Clause | [OpenBLAS.txt](OpenBLAS.txt) |
| CLAPACK | alphacep/clapack v3.2.1; BSD系 | [CLAPACK.txt](CLAPACK.txt) |
| libf2c | CLAPACK v3.2.1同梱; 独自の許諾条件 | [libf2c.txt](libf2c.txt) |
| MinGW-w64 CRT等 | Debian 11向けMinGW-w64、各ソースの許諾条件 | [MinGW-w64-runtime.txt](MinGW-w64-runtime.txt)、該当箇所がある場合の [LGPL-2.1.txt](LGPL-2.1.txt) |

上流ビルドがVosk自身、Kaldi、OpenFstのgit cloneでコミットを固定していないため、当時の正確な全依存物のコミット・リンクされたオブジェクト・NOTICE・個別著作権表示はバイナリのハッシュだけでは確定できない。Kaldi/OpenFstの原文は今回取得した上流参照版であり、配布時点のソースだと断定しない。MinGW-w64 runtime原文にはWine由来ヘッダ等のLGPLの説明もあるため、原文を保存したことだけでLGPL対象コードの有無や追加義務の充足を断定しない。必要に応じ上流からビルド来歴を確認するか、依存物を固定して再現可能なビルドに変更し、対象ファイルのライセンス・NOTICE・ソース提供条件を確定する。

## 5. モデルとWhisperの扱い

- Vosk日本語モデル `vosk-model-small-ja-0.22` は [公式モデル一覧](https://alphacephei.com/vosk/models) でApache-2.0を確認。現在はLibrary以下への個別ダウンロードでリポジトリに同梱していない。完成版に同梱する場合、モデルZIPに含まれるLICENSE・NOTICE・README等を確認して保持し、Apache原文を配布物に含める。
- whisper.unity 1.4.0はUPMのGit参照（MIT）、whisper.cpp v1.7.5（MIT）、Whisperコード・モデル（MIT）。本番採用対象外。現リポジトリにはパッケージ参照のみを含み、モデルは個別取得。[whisper.unityのライセンス](https://github.com/Macoron/whisper.unity/blob/1.4.0/LICENSE.MD)、[whisper.cpp LICENSE](https://github.com/ggml-org/whisper.cpp/blob/v1.7.5/LICENSE)、[Whisper LICENSE](https://github.com/openai/whisper/blob/main/LICENSE)。完成版にパッケージのネイティブライブラリ等が入る場合は実際の内容を調べてそのライセンス原文・依存物の表示も同梱する。

## 6. ゲーム配布・レビュー時の手順

Git管理中はこのフォルダをDLLと共に保持する。Windows x64の完成版を配布する際は実際に含まれるDLL・モデル・その他の依存物を確認し、該当するライセンス原文と表示・対応ソース案内を配布ZIPのルート（例: ThirdPartyLicenses/）に同梱する。Unityはリポジトリ直下のこのフォルダを自動コピーしないので、ビルド後に明示的にコピーする。不要な検証ライブラリは本番に含めないよう担当者が別途整理する。

- [x] Vosk配布ZIPとGitHubの6ファイルの一致確認
- [x] GCC/MinGW依存DLL3本とDebianパッケージの一致、版の特定
- [x] 確認できた原文と対応ソース案内を記録
- [ ] GCC系の指定ソース一式を実際に取得可能か確認し、配布期間中のアクセス確保
- [ ] libvosk.dllの当時の静的リンク依存物・MinGW CRTの来歴と、必要な個別表示・追加条件の確定
- [ ] 最終ビルドの実ファイルと表示・ライセンス・対応ソース案内を照合

この文書は確認済み事項と残作業を記録したものであり、再配布条件をすべて充足したという認定ではない。既存DLLを含むPRのマージ前に未完了の配布条件を作業者が確認すること。Unityのプラットフォーム設定と実動作確認は検証報告書を参照。

## 7. 原文の取得元

- [Apache-2.0.txt](Apache-2.0.txt): [上流原文](https://github.com/alphacep/vosk-api/blob/v0.3.45/COPYING)
- [GPL-3.0.txt](GPL-3.0.txt): [上流原文](https://github.com/gcc-mirror/gcc/blob/releases/gcc-10.2.0/COPYING3)
- [GCC-Runtime-Library-Exception-3.1.txt](GCC-Runtime-Library-Exception-3.1.txt): [上流原文](https://github.com/gcc-mirror/gcc/blob/releases/gcc-10.2.0/COPYING.RUNTIME)
- [LGPL-2.1.txt](LGPL-2.1.txt): [上流原文](https://github.com/gcc-mirror/gcc/blob/releases/gcc-10.2.0/COPYING.LIB)（参照用。対象コードの有無は未確認）
- [Winpthreads.txt](Winpthreads.txt): [上流原文](https://github.com/mingw-w64/mingw-w64/blob/v8.0.0/mingw-w64-libraries/winpthreads/COPYING)
- [MinGW-w64-runtime.txt](MinGW-w64-runtime.txt): [上流原文](https://github.com/mingw-w64/mingw-w64/blob/v8.0.0/COPYING.MinGW-w64-runtime/COPYING.MinGW-w64-runtime.txt)
- [Winpthreads-dll-math.txt](Winpthreads-dll-math.txt): [上流原文](https://github.com/mingw-w64/mingw-w64/blob/v8.0.0/mingw-w64-libraries/winpthreads/src/libgcc/dll_math.c)（冒頭の著作権・許諾コメントのみを原文のまま抽出）
- [Kaldi.txt](Kaldi.txt): [上流原文](https://github.com/alphacep/kaldi/blob/8b7fecf92b329b7253d9d1cd97898c8b13f9aef3/COPYING)
- [OpenFst.txt](OpenFst.txt): [上流原文](https://github.com/alphacep/openfst/blob/18e94e63870ebcf79ebb42b7035cd3cb626ec090/COPYING)
- [OpenBLAS.txt](OpenBLAS.txt): [上流原文](https://github.com/OpenMathLib/OpenBLAS/blob/v0.3.20/LICENSE)
- [CLAPACK.txt](CLAPACK.txt): [上流原文](https://github.com/alphacep/clapack/blob/v3.2.1/COPYING)
- [libf2c.txt](libf2c.txt): [上流原文](https://github.com/alphacep/clapack/blob/v3.2.1/F2CLIBS/libf2c/Notice)

