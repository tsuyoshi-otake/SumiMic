<img src="src/Windows/Logo.png" alt="" width="72" height="72">

# SumiMic 0.7.1

SumiMic は Microsoft Teams や Discord で使える Windows x64 向けの仮想マイクアプリ（試作版）です。既定の「自分の声だけを残す」で周囲の話し声を抑えます。打鍵音や空調音も気になるときは「環境音を抑える」を追加でオンにできます。音声は端末内で処理します。NVIDIA 製 GPU や RTX Voice は不要です。

**[Windows x64 インストーラーをダウンロード](https://github.com/tsuyoshi-otake/SumiMic/releases/download/v0.7.1/SumiMic-0.7.1-Setup-x64.exe)**　[リリースノートと SHA-256](https://github.com/tsuyoshi-otake/SumiMic/releases/tag/v0.7.1)

v0.7.0 をお使いの方は、通話を終えて送信を停止し、画面右上の「アップデート」を押してください。登録した声、テーマ設定、USB ID を引き継ぎます。

Windows の USB Audio と同梱の [USBip-win2](https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1) で仮想マイクを構成できます。VB-CABLE は不要です。初期候補の [USB ID](#usb-id) は個人テスト専用です。Windows 実機での認識と実際の通話は未確認です。[検証の範囲](VERIFICATION.md) を確認してください。

![模擬マイクと SumiMic 仮想マイクを選択した画面](docs/SumiMic.png)

## インストール

[セットアップの選択画面](docs/SumiMic-setup.png)

**SumiMic-0.7.1-Setup-x64.exe の1本で、本体と仮想マイクを導入できます。** .NET、音声処理ライブラリ、両モデル、USBip の公式インストーラーを同梱しています。SumiMic 本体と統合セットアップは未署名です。入手元と SHA-256 を確認してください。

1. USBip の開発元は [復元ポイントの事前作成](https://github.com/vadimgrn/usbip-win2/blob/v.0.9.8.1/README.md#install-usbip) を推奨しています。**導入中は USB 3.0 ハブが再起動して接続機器が一時的に切れます。** ファイル転送、通話、録音を終了し、管理対象 PC では組織の許可を確認してください。
2. 初期選択は「SumiMic と仮想マイクを設定する」（USBip）です。通話で使う場合はそのまま「次へ」を押します。SumiMic は現在のユーザー用に `%LOCALAPPDATA%\Programs\SumiMic` に入ります。
3. [USB ID](#usb-id) を確認して「インストール」を押します。個人テストで初期候補を使う場合は、画面の確認欄にチェックを入れます。
4. USBip が未導入の場合は、管理者承認の画面で発行元 Cloudyne Systems (Scheibling Consulting AB) を確認してください。公式の USBip クライアント、仮想 USB ドライバー、Visual C++ ランタイムを導入します。Windows は自動で再起動しません。再起動の案内が出た場合は作業を保存して再起動します。
5. [自分の声を登録](docs/SumiMic-register.png) で物理マイクを選択し、静かな場所で「声を4秒録音」を押して例文を読み上げます。試聴はヘッドホンをつけて「4秒録音して試聴」を押し、もう一度話します。「録り直す」も使えます。
6. 「このPCに保存して次へ」を押すと、次回も同じ見本で使えます。「今はスキップ」でも導入できます。デスクトップかスタートメニューから SumiMic を開いてください。

「SumiMic 本体のみ」なら管理者権限は不要です。後から「接続手順」→「仮想マイクを追加する（USBip）」で追加できます。ポータブル ZIP 版でもこの方法が使えます。既存の USBip の置き換えは行いません。標準の場所 `C:\Program Files\USBip\usbip.exe` にあるクライアントを利用します。

本体を削除するにはトレイの「終了」を選び、Windows の「設定」→「アプリ」から SumiMic をアンインストールします。共用の USBip は残ります。他に使っていなければ同じ画面から USBip も削除できます。

## USB ID

[USB ID の設定画面](docs/SumiMic-usb-id.png)

- VID（ベンダー ID）と PID（製品 ID）を、それぞれ半角の16進数で4桁ずつ指定します。初回は VID に `1209`、PID に `000F` が表示されます。保存済みの場合は前回の値が優先されます。
- [pid.codes の共有 ID 1209:000F](https://pid.codes/1209/000F/) は**個人テスト専用**です。ほかの機器と重複する場合があります。同じ ID の機器と併用しないでください。この ID を割り当てた機器は配布・販売できません。ほかの用途では使用権のある ID を設定してください。
- SumiMic の「接続手順」から変更・消去できます。送信を停止してから設定を保存し、画面を閉じてください。設定は現在の Windows ユーザーに保存されます。ID が未設定でも、声の登録・試聴・既存の VB-CABLE への送信は利用できます。

## Teams と Discord で使う手順

実際のマイクを入力にし、出力先に「SumiMic 仮想マイク（USBip）」を選びます。USBip と USB ID が設定済みなら、SumiMic 起動時に無音のマイクを接続します。Windows の「設定」→「システム」→「サウンド」→「入力」を確認し、通話アプリでも SumiMic の出力先の下に表示されたマイク名を選びます。通常は「マイク (SumiMic)」です。USBip は接続用ソフトの名前です。表示されなければ「デバイスを再検出」を押し、マイクの一覧を開き直してください。**声を届けるには「送信を開始」を押します。**

| アプリ | 設定場所 | マイク |
| --- | --- | --- |
| Microsoft Teams | 設定 → デバイス → マイク。会議中はマイク横のメニュー | SumiMic |
| Discord | ユーザー設定 → 音声・ビデオ → 入力デバイス | SumiMic |

スピーカーはヘッドホンのままにします。会議参加前に入力メーターやテスト通話で音声を確認してください。声が途切れる場合は、通話アプリ側のノイズ抑制や自動感度調整を変更できる範囲でオフにして比較します。

「送信を停止」すると物理マイクと推論処理を解放し、仮想マイクは無音で残ります。終了や切断で仮想マイクが消えると、通話アプリが別のマイクを選ぶ場合があります。**終了前に通話をミュートし、再接続後は入力先を確認してください。**

VB-CABLE を導入済みなら、USBip を導入せずに出力先を CABLE Input、通話アプリのマイクを CABLE Output にできます。トラブル時の手順と削除方法は [START.txt](START.txt) にあります。

## 追加ドライバーを入れられない場合

Windows で Teams と Discord の両方から選べる独立した録音デバイスを提供するため、現在の SumiMic は仮想マイクを選んだときに USBip を利用します。本体だけなら試聴ができ、既に VB-CABLE がある場合はそれを送信に使えます。仮想デバイスの追加が禁止されている PC では、Teams と Discord の内蔵ノイズ抑制も選択肢です。その場合は SumiMic のモデルを通りません。

専用の仮想オーディオドライバーを通常設定の Windows 10 / 11 x64 で配布するには、原則として [Microsoft のドライバー署名](https://learn.microsoft.com/windows-hardware/drivers/dashboard/driver-signing-reqs) が必要です。0.7.1 には独自のカーネルドライバーを含めていません。

## ノイズ除去モード

初期状態では「自分の声だけを残す」がオンです。**「環境音を抑える」を押すと[両方がオン](docs/SumiMic-both.png)になります。** 片方だけ使うにはもう片方を押してチェックを外してください。誤って無処理のマイクを送らないよう、少なくとも一つ選びます。切り替えるときは送信を停止します。

| モード | 用途 | 処理 |
| --- | --- | --- |
| 環境音を抑える | 打鍵音や空調音を抑えたいとき | [DPDFNet2 48 kHz HR](https://huggingface.co/Ceva-IP/DPDFNet) が10 ms単位で処理。単独で強さ0%にすると原音に音量設定だけを適用します。 |
| 自分の声だけを残す | 周囲の人の話し声を抑えたいとき | [VoxLock v2](https://huggingface.co/arbazsiddiqui/voxlock) が登録した声を抽出。内部16 kHz。標準は80 ms、低遅延は40 ms、省CPUは160 msです。 |

[両方オン](src/Core/CombinedFilter.cs) では VoxLock が登録した声を先に抽出し、DPDFNet2 が10 ms単位で残った環境音を抑えます。除去の強さを0%にしても声の抽出は有効です。音量補正は最後の1回だけです。DPDFNet2 の分だけ約50 msの処理上の遅延が加わり、CPU とメモリ使用量も増えます。音切れや声のこもりが出る場合は「環境音を抑える」をオフにして比較してください。

## 声の登録と保存

「自分の声だけを残す」は声の登録が必要です。セットアップをスキップした場合は「声を4秒登録」を押して普段の声で話してください。登録中に周りの声が入った場合は、静かな場所で「再登録」を押します。

- セットアップの保存ボタンかアプリの「このPCに保存」を押すと、録音のうち連続した3秒の音声と入力マイクの識別子を Windows DPAPI で暗号化し、現在のユーザーの `%LOCALAPPDATA%\SumiMic\voice-v1.dat` に保存します。同じ Windows ユーザーで復元できます。
- 保存せずに使った声はアプリの終了時に消えます。「再登録」だけでは以前の保存分は変わりません。「保存分を更新」で置き換えます。「削除」で保存分と使用中の見本を両方消去します。アンインストールでも保存ファイルが削除されます。
- 試聴の録音はファイルに保存しません。音声は更新の確認・取得時も送信しません。

送信中は仮想マイクを入力にしている別のアプリにも処理後の音が届きます。周囲の会話が残ったり、本人の声が途切れたりする場合があります。機密性が必要な場面ではマイクをミュートしてください。

## 常駐・テーマ・アップデート

[設定画面](docs/SumiMic-settings.png)

- **× と最小化でタスクトレイに格納します。送信中なら送信は続きます。** アイコンをクリックして再表示します。右クリックで「送信を停止」または「終了」を選べます。デスクトップからもう一度起動しても同じ画面を開きます。
- 「設定」でダークモード（既定）とライトモードを切り替えられます。ダークモードではチャコールグレーの背景に、選択したモードを黒地と白いチェックで示します。「Windows のサインイン時にトレイで起動」は初期状態でオフです。オンにしても録音と送信は自動で開始しません。
- 上部の「アップデート」を押すと GitHub の最新正式版を調べ、新版があれば Windows x64 インストーラーを取得し、ファイル名・URL・サイズ・GitHub が公開する SHA-256 を確認して本体を更新し、再起動します。更新時は USBip の再導入や声の再登録は行いません。本体とインストーラーは未署名です。
- 起動時と12時間ごとの更新確認は既定でオンです。「設定」でオフにできます。トレイ待機中の自動適用は希望する場合にオンにしてください。録音、試聴、送信中と未保存の声があるときは更新を保留します。更新時に仮想マイクが一時的に消えるため、通話を終了してから更新してください。
- v0.6.0 からはインストーラーで更新してください。アプリ内更新は v0.7.0 以降で使えます。

## 遅延と音切れを調整する

[送信中の画面例とメーターの配置](docs/SumiMic-voice.png)

VoxLock の「処理単位」は、最初は「標準　80 ms」で試してください。PC に余力があれば「低遅延　40 ms」、音切れや負荷警告が続くときは「省CPU　160 ms」を選べます。160 ms 設定はまとめて処理する時間を長くするため、声が相手に届くまでの待ち時間も増えます。設定変更の前に送信を止めてください。環境音だけが気になるときは DPDFNet2 を試してください。

| 送信中の表示 | 読み方 |
| --- | --- |
| 処理 48.5 / 80 ms | 左は推論と音量調整を含む処理時間の移動平均、右は処理する音声の長さです。左が右に近いと音切れが起きやすくなります。 |
| 再生待ち 65 ms | 処理後、仮想マイクへの転送を待っている音声の長さです。音声デバイスと通話アプリ側の遅延は含みません。 |
| 音切れ 0 回 | 送信開始後、処理済み音声の不足で無音を挿入し始めた回数と、再生待ちの上限を超えて音声を破棄した回数の合計です。 |

音声デバイスの進み方にずれが続くと、処理後の音声から波形が似た部分を探し、3 ms のクロスフェードで約3〜12 msずつ長さを調整します。補正中は音のつながりが変わる場合があります。この補正は音切れの回数に含みません。処理が遅れたときは、一時的に最大40 msの余裕を追加し、安定後に段階的に戻します。入力の滞留が上限を超えた場合は送信を停止します。

[モード別の CPU 負荷の測定結果](VERIFICATION.md#cpu) を掲載しています。手元の PC での使用率は、Windows のタスク マネージャーで送信中の SumiMic の「CPU」列を確認してください。PC 全体の使用率が低くても、音声処理を担当する1スレッドが処理時間を使い切ると音が途切れる場合があります。

## 音量を自動調整

「音量を自動調整」は初期設定でオンです。まず出力音量100%で試聴してください。声が小さいときは緩やかに持ち上げ、大きいときは素早く下げます。送信中も切り替えられ、右側に現在の補正量が表示されます。出力音量は自動調整後の音に適用され、0%でミュートになります。チェックを外すと手動設定に戻ります。

両モデルともノイズ除去後の音声を10 msごとに測ります。発話中の短時間の実効値を約−20 dBFSに近づけ、増幅は最大＋12 dB、通常の減衰は最大18 dBに制限します。さらに、今の10 ms区間でピークが−1 dBFSを超えそうなときは、必要な分だけゲインを抑えます。追加の先読みバッファーはありません。

静かな区間では増幅を止め、約250 msの間を置いて補正を解除します。声の検出には音量やピークの特徴を使うため、大きな環境音が残っていると一緒に持ち上がることがあります。マイクの入力段ですでに割れた音は復元できません。

## CPU の選択

上部の DSP 欄で現在の方式を確認できます。「自動」では CPU と OS の両方で使える方式を AVX-512、AVX2、SSE2 の順に選びます。手動で切り替える場合は送信を停止し、表示された選択肢から指定してください。起動時は毎回「自動」です。DSP 設定はこのアプリの音声処理に適用され、ONNX Runtime は推論用の命令を独立して選びます。

## 実装

- [native/sumidsp.S](native/sumidsp.S) に共通処理と SSE2 版、[native/wide.inc](native/wide.inc) に AVX2 と AVX-512F 版を実装しました。960点の FFT、逆変換、両モデルのオーバーラップ加算、96タップ FIR による48↔16 kHz変換、ミックス、クリップ、ピーク検出を処理します。不規則な入力の並べ替えは共通です。
- [native/levels.inc](native/levels.inc) で二乗和の計算とゲインの線形補間を3方式に対応させました。[OutputLevel.cs](src/Core/OutputLevel.cs) がフレームごとに補正量を決定します。[native/playout.inc](native/playout.inc) でステレオ出力と補正位置の探索を処理します。DLL には Windows x64 呼び出し規約の32関数があり、[DspMode.cs](src/Core/DspMode.cs) と [NativeDsp.cs](src/Core/NativeDsp.cs) が実行環境に対応した関数だけを選びます。
- [src/Core](src/Core) に C# の推論制御、ストリーム状態、係数テーブル、音量調整、有限長の音声キューがあります。モデル計算には ONNX Runtime 1.32.0 の CPU 実行プロバイダーを使います。推論用メモリは最初に割り当て、入出力を OrtIoBinding で固定します。初回と通常時、再帰状態を入れ替える方向ごとに用意した設定を再利用します。2モデルは切り替え式です。
- [src/Windows](src/Windows) は Avalonia と NAudio WASAPI の共有モードを使います。48 kHz のモノラル入力を処理します。試聴は録音デバイスを閉じた後に既定の再生先に出力します。試聴中は録音バッファーを再利用し、ステレオ化は再生時に必要な分だけ行います。
- [LocalMic.cs](src/Core/LocalMic.cs) と [UsbMicrophone.cs](src/Core/UsbMicrophone.cs) は USB/IP と USB Audio Class 1.0 の録音専用デバイスを実装しています。USBip の接続は 127.0.0.1 上の一時ポート限定です。起動ごとのバス ID と単一接続を使用し、物理 USB 機器の転送や外部ネットワークへの公開はしません。USB には 48 kHz モノラル PCM16 を渡します。従来の VB-CABLE 出力では左右に同じ音を渡します。
- メモリ節約のため、ビルド時に ONNX モデルを ORT 形式に変換し、実行時にマッピングします。DPDFNet2 では重みの追加コピーを抑えます。VoxLock は声の登録処理の終了後に通話用モデルを開きます。推論用の状態テンソルは停止時に明示的に解放します。
- 推論は専用スレッドで走ります。[PlayoutBuffer.cs](src/Core/PlayoutBuffer.cs) が再生待ちの量を監視し、入出力のずれを補正します。音声の供給が途切れた部分は無音で埋めます。入力キューのあふれ、モデルの例外、デバイス切断などでは送信を停止します。話者抽出時に未処理のマイク音へ切り替える経路はありません。
- 依存ライブラリとモデルの出典は [licenses/THIRD-PARTY.txt](licenses/THIRD-PARTY.txt) を参照してください。統合セットアップは [NSIS](installer/SumiMic.nsi) で作成します。[DriverSetup.cs](src/Windows/DriverSetup.cs) が既存の導入状況と同梱セットアップの SHA-256 を確認します。管理者承認を求めるのは公式 USBip の導入時だけです。

## ロゴ

[disk-manage](https://github.com/tsuyoshi-otake/disk-manage) と [sakura-input](https://github.com/tsuyoshi-otake/sakura-input) の斜めの切り替えと陰影を参考に、マイクのシルエットを描きました。

[マスター SVG](art/SumiMic.svg) から UI 用 PNG と Windows 用の7サイズの ICO を作成します。素材を変更したときは Inkscape と ImageMagick 7 が利用できる環境で `bash scripts/icons.sh` を実行してください。通常のビルドには生成済みのファイルを使用します。

## ソースから Windows x64 版をビルドする

.NET SDK 10、Python 3.11 以降、初回のインターネット接続が必要です。Windows PowerShell の例です。

```powershell
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install ziglang==0.14.1
.\.venv\Scripts\python.exe scripts\build.py
```

ビルドスクリプトは Hugging Face の固定リビジョンから3ファイルを入手し、SHA-256 を確認します。既存モデルのハッシュが違う場合は上書きせずに停止します。GitHub の固定リリースから USBip セットアップを取得し、SHA-256 を確認します。LLVM でアセンブルして DLL をリンクし、OrtPack で変換した3モデルと自己完結型の Windows アプリ、インストーラーを dist/SumiMic-0.7.1-Windows-x64.zip にまとめます。ビルド工程はドライバーをインストールしません。配布版の利用には Python、Zig、.NET SDK は不要です。

統合 EXE はポータブル版を作った後、amd64-unicode のスタブとプラグインを備えた NSIS 3.11 の makensis を PATH に追加して生成します。Debian 13 の nsis と nsis-common で確認しました。

```powershell
.\.venv\Scripts\python.exe scripts\setup.py
```

出力は dist/SumiMic-0.7.1-Setup-x64.exe です。ビルド時にポータブル版を一時展開し、同じファイル一覧からインストールと削除の対象を生成します。セットアップの /S はアプリとショートカットを導入し、声の登録を開きません。ドライバーの追加には画面上の選択と管理者承認が必要です。

### テスト

ビルド後に以下を実行します。既定のテストは合成信号と模擬デバイスを使用し、実際のマイクを開きません。

```powershell
dotnet run --project checks-ui -c Release -p:UsedAvaloniaProducts= -- --check-setup build/driver/USBip-0.9.8.1-x64.exe
dotnet run --project tests -c Release -- models --all
dotnet run --project tests -c Release -- --bench models
dotnet run --project tests -c Release -- --cpu models
dotnet run --project tests -c Release -- --memory models voice
dotnet run --project checks-ui -c Release -p:UsedAvaloniaProducts=
```

Linux x86-64 では Python 環境に同じ ziglang を入れ、.NET SDK 10、GCC、binutils、bash と日本語フォントを用意します。

```bash
python scripts/models.py
bash scripts/native.sh
bash scripts/test-win64.sh models --all
dotnet run --project checks-ui -c Release -p:UsedAvaloniaProducts=
python scripts/build.py
```

配布版と同じ条件で試す場合は、テストの models を展開後の SumiMic/models のパスに置き換えます。ソース直下の models は開発用 ONNX です。--cpu は合成入力で各モードを3回測定します。cpu_s_per_s は音声1秒分に使った CPU 秒、wall_s_per_s は実際に経過した秒数です。--memory は noise、voice、eco のいずれかを指定し、開始と停止を3回繰り返してメモリを記録します。checks-ui でも同じ引数が使えます。

--bench は定常状態の処理時間と推論スレッドの .NET メモリ割り当てを測ります。合成信号が既定です。テストの --all を指定すると、利用可能な全方式で両モデルの出力も比較します。test-win64.sh は Windows 用 DLL とテスト対象の機械語セクションをバイト比較し、Microsoft x64 呼び出し規約で DSP と推論のテストを行います。checks-ui は模擬デバイスを使った画面操作と、build/screen.png、build/voice.png の描画を行います。テスト方法と動作確認の範囲は [VERIFICATION.md](VERIFICATION.md) にまとめています。
