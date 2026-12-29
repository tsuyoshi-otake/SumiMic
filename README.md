# SumiMic 0.3.0

Windows x64 用のマイク音声処理アプリです。日本語の画面からマイクとモードを選択し、処理後の音声を VB-CABLE 経由で Discord などに渡せます。学習済みモデルは CPU でローカル実行します。

![模擬マイクと仮想ケーブルを選択した画面](docs/SumiMic.png)

## 使い方

1. 配布版の SumiMic-0.3.0-Windows-x64.zip をすべて展開し、SumiMic.exe を起動します。.NET と学習済みモデルは同梱しています。
2. 物理マイクとモードを選び、「4秒録音して試聴」で確認します。Windows の既定の再生先をヘッドホンにしてください。試聴だけなら仮想ケーブルは不要です。
3. [VB-Audio 公式サイト](https://vb-audio.com/Cable/) から Windows 用 VB-CABLE を取得します。展開後に VBCABLE_Setup_x64.exe を管理者として実行し、Install Driver を選んで再起動します。すでに導入済みの場合はこの手順を省略できます。
4. 下表のとおりに接続して「送信を開始」を押します。Discord のマイクテストで音量を確認します。Discord のノイズ抑制と、設定にあれば自動ゲイン調整をオフにすると、二重処理を避けられます。

| 設定箇所 | 選ぶデバイス |
| --- | --- |
| SumiMic のマイク | 使用する物理マイク |
| SumiMic の出力先 | CABLE Input |
| Discord の「音声・ビデオ」→ 入力デバイス | CABLE Output |
| Windows の既定の出力、Discord の出力 | ヘッドホンなど |

送信中は SumiMic を起動したままにしてください。停止後、直接マイクを使う場合は Discord 側の入力も切り替えます。詳細は [START.txt](START.txt) にあります。配布版は未署名です。DLL の読み込みに失敗した場合は展開漏れと [Visual C++ x64 ランタイム](https://learn.microsoft.com/ja-jp/cpp/windows/latest-supported-vc-redist) を確認してください。

## どちらのモードを使うか

| モード | 用途 | 処理 |
| --- | --- | --- |
| 環境音を抑える | タイピングや空調など | [DPDFNet2 48 kHz HR](https://huggingface.co/Ceva-IP/DPDFNet) が10 ms単位で処理。強さ0%では原音に音量設定だけを適用します。 |
| 自分の声を残す | 他の人の話し声 | [VoxLock v2](https://huggingface.co/arbazsiddiqui/voxlock) が登録した声を抽出。内部16 kHz。標準は80 ms、低遅延は40 ms、省CPUは160 msです。 |

VoxLock では静かな場所で4秒間、自分の声を登録します。その中の連続した3秒を使用します。登録音声はアプリのメモリ内に保持し、「削除」と終了時に消去します。試聴の録音もファイルへ保存しません。送信中はケーブルを入力にしている別のアプリにも処理後の音が届きます。周囲の会話が残ったり、本人の声が途切れたりする場合があります。機密性が必要な場面ではマイクをミュートしてください。

## 遅延と音切れを調整する

[送信中の画面例とメーターの配置](docs/SumiMic-voice.png)

VoxLock の「処理単位」は、最初は「標準　80 ms」で試してください。PC に余力があれば「低遅延　40 ms」、音切れや負荷警告が続くときは「省CPU　160 ms」を選べます。160 ms 設定はまとめて処理する時間を長くするため、声が相手に届くまでの待ち時間も増えます。設定変更の前に送信を止めてください。環境音だけが気になるときは DPDFNet2 を試してください。

| 送信中の表示 | 読み方 |
| --- | --- |
| 処理 48.5 / 80 ms | 左は推論と音量調整を含む処理時間の移動平均、右は処理する音声の長さです。左が右に近いと音切れが起きやすくなります。 |
| 再生待ち 65 ms | 処理後、仮想ケーブルへの書き出しを待っている音声の長さです。音声デバイスと Discord 側の遅延は含みません。 |
| 音切れ 0 回 | 送信開始後、処理済み音声の不足で無音を挿入し始めた回数と、再生待ちの上限を超えて音声を破棄した回数の合計です。 |

音声デバイスの進み方にずれが続くと、処理後の音声から波形が似た部分を探し、3 ms のクロスフェードで約3〜12 msずつ長さを調整します。補正中は音のつながりが変わる場合があります。この補正は音切れの回数に含みません。処理が遅れたときは、一時的に最大40 msの余裕を追加し、安定後に段階的に戻します。入力の滞留が上限を超えた場合は送信を停止します。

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
- [src/Windows](src/Windows) は Avalonia と NAudio WASAPI の共有モードを使います。48 kHz のモノラル入力を処理し、左右に同じ音を出力します。送信先は VB-CABLE に限定し、試聴の際は録音デバイスを閉じた後に既定の再生先に出力します。
- 推論は専用スレッドで走ります。[PlayoutBuffer.cs](src/Core/PlayoutBuffer.cs) が再生待ちの量を監視し、入出力のずれを補正します。音声の供給が途切れた部分は無音で埋めます。入力キューのあふれ、モデルの例外、デバイス切断などでは送信を停止します。話者抽出時に未処理のマイク音へ切り替える経路はありません。
- 依存ライブラリとモデルの出典は [licenses/THIRD-PARTY.txt](licenses/THIRD-PARTY.txt) を参照してください。仮想デバイス用のドライバーは別途必要です。

## ソースから Windows x64 版をビルドする

.NET SDK 10、Python 3.11 以降、初回のインターネット接続が必要です。Windows PowerShell の例です。

```powershell
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install ziglang==0.14.1
.\.venv\Scripts\python.exe scripts\build.py
```

ビルドスクリプトは Hugging Face の固定リビジョンから3ファイルを入手し、SHA-256 を確認します。既存モデルのハッシュが違う場合は上書きせずに停止します。次に LLVM でアセンブルして DLL をリンクし、自己完結型の Windows アプリとモデルを dist/SumiMic-0.3.0-Windows-x64.zip にまとめます。配布版の利用には Python、Zig、.NET SDK は不要です。

### テスト

ビルド後に以下を実行します。既定のテストは合成信号と模擬デバイスを使用し、実際のマイクを開きません。

```powershell
dotnet run --project tests -c Release -- models --all
dotnet run --project tests -c Release -- --bench models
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

--bench は定常状態の処理時間と推論スレッドの .NET メモリ割り当てを測ります。合成信号が既定です。テストの --all を指定すると、利用可能な全方式で両モデルの出力も比較します。test-win64.sh は Windows 用 DLL とテスト対象の機械語セクションをバイト比較し、Microsoft x64 呼び出し規約で DSP と推論のテストを行います。checks-ui は模擬デバイスを使った画面操作と、build/screen.png、build/voice.png の描画を行います。テスト方法と動作確認の範囲は [VERIFICATION.md](VERIFICATION.md) にまとめています。
