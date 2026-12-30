<img src="src/Windows/Logo.png" alt="" width="64" height="64">

# SumiMic

SumiMic は **打鍵音や周りの話し声を抑えて、Teams や Discord に自分の声を届ける** Windows 用の仮想マイクです。音声は PC 内で処理します。CPU だけでも使えます。RTX Voice や VB-CABLE は不要です。

**[Windows x64 版をダウンロード（v0.7.15・試作版）](https://github.com/tsuyoshi-otake/sumi-mic/releases/download/v0.7.15/SumiMic-0.7.15-Setup-x64.exe)**　·　[動画](#video)　·　[使い方](#start)　·　[設定の選び方](#filters)　·　[更新方法](#update)　·　[SHA-256](https://github.com/tsuyoshi-otake/sumi-mic/releases/download/v0.7.15/SumiMic-0.7.15-SHA256SUMS.txt)

<a id="video"></a>

[![SumiMic の使い方と効果を動画で見る。打鍵音の処理前後を波形と音声で比較します（1分23秒）](docs/video/guide-preview.gif)](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@fdba0081d1856aa8771246c44c072be38d2d1798/docs/video/guide.mp4)

**[▶ 使い方と効果（1分23秒）](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@fdba0081d1856aa8771246c44c072be38d2d1798/docs/video/guide.mp4)**　[声の登録から](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@fdba0081d1856aa8771246c44c072be38d2d1798/docs/video/guide.mp4#t=12) · [子ども二人の比較から](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@fdba0081d1856aa8771246c44c072be38d2d1798/docs/video/guide.mp4#t=38) · [Teams・Discord の設定から](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@fdba0081d1856aa8771246c44c072be38d2d1798/docs/video/guide.mp4#t=63)

**[▶ フィルター別に聴き比べる（2分28秒）](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@fdba0081d1856aa8771246c44c072be38d2d1798/docs/video/filters.mp4)**　[女性と子どもの声](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@fdba0081d1856aa8771246c44c072be38d2d1798/docs/video/filters.mp4#t=57) · [声を分けきれない例](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@fdba0081d1856aa8771246c44c072be38d2d1798/docs/video/filters.mp4#t=98) · [音量の自動調整](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@fdba0081d1856aa8771246c44c072be38d2d1798/docs/video/filters.mp4#t=127)

操作は字幕と画面で説明します。音声が流れるのは比較中だけです。[見たい場面を選ぶ](docs/video/README.md)

<a id="demo"></a>

## 音声デモで効果を聴き比べる

**▶ を押すと、同じ録音が「処理前 → 短い無音 → 処理後」の順に流れます。** 1本約10〜16秒です。最初は音量を小さめにしてください。

| 試聴する場面 | 使う設定 | この録音でどう変わる？ |
| --- | --- | --- |
| [▶ キーボードの打鍵音](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/keys-noise.mp3) | 環境音を抑える | 「小型バスです」の後のカタカタ音がほぼ消えます。 |
| [▶ 掃除機の音](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/vacuum-noise.mp3) | 環境音を抑える | モーター音が弱まり、「観光の目玉です」が聞き取りやすくなります。 |
| [▶ 日本語で二人が同時に話す](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/voices-standard.mp3) | 自分の声だけを残す | 「小型バス」の声が小さくなり、「極夜」の説明が残ります。 |
| [▶ 子どもが横で数字を読む](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/interrupt-standard.mp3) | 自分の声だけを残す | 「Nine, one, five, six」が弱まり、「観光客」が聞き取りやすくなります。 |
| [▶ 女性と子どもが同時に話す](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/woman-multi.mp3) | 自分の声だけを残す＋多人数AI | 女性の「Too long, too short」が残ります。子どもの声も少し聞こえます。 |
| [▶ 話し声・打鍵音・掃除機](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/room-both.mp3) | 両方オン | 子どもの声と、話し終えた後の打鍵音が弱まります。 |
| [▶ 小さな声から大きな声へ](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/levels-auto.mp3) | 音量を自動調整 | 同じ文を2回ずつ再生します。音量差が約18 dBから約10 dBに縮まります。 |

**子ども二人のうち、どちらの声を残せる？**　同じ録音で、登録する声だけを入れ替えました。多人数AI で [▶ 数字を読む子を登録](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/count-multi.mp3) と [▶ 質問する子を登録](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/swap-multi.mp3) を聴き比べてください。[▶ 二人の声が残ってしまう例](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/similar-multi.mp3) もあります。

**[全10パターンをフィルター別に聴く](docs/audio/README.md)**　[▶ 従来の重なり対策](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/count-focus.mp3)や、環境音除去と組み合わせた場合も比較できます。

デモは公開されている読み上げ音声、打鍵音の録音、合成した掃除機音を使い、v0.7.15 の CPU 版で処理しました。音量調整の例を除き、自動音量調整はオフです。[音源と比較条件](docs/audio/SOURCES.md)

<a id="start"></a>
<a id="インストール"></a>
<a id="usb-id"></a>

## Teams・Discord で使う

**準備**　仮想マイクには同梱の USBip を使います。ドライバーの初回導入には管理者の承認が必要です。導入中に USB 機器が一時的に切れることがあるため、ファイル転送や通話を終えてください。アプリとセットアップは未署名です。[導入前の確認事項](GUIDE.md#インストール)

1. **インストールする**　[セットアップ](docs/SumiMic-setup.png)で「SumiMic と仮想マイクを設定する」を選びます。初期表示の [USB ID](GUIDE.md#usb-id) `1209:000F` は個人テスト専用です。
2. **自分の声を登録する**　[声の登録画面](docs/SumiMic-register.png)で普段使うマイクを選び、静かな場所で「声を4秒録音」を押して例文を読みます。「このPCに保存して次へ」で次回も使えます。環境音だけを抑える場合はスキップできます。
3. **SumiMic をオンにする**　「マイク」に実際のマイク、「出力先」に「SumiMic 仮想マイク（USBip）」を選びます。[フィルターを選び](#filters)、「マイクをオンにする」を押します。
4. **通話アプリで SumiMic を選ぶ**　下の表の場所で、SumiMic の「出力先」の下に表示されるマイク名を選びます。スピーカーは普段のヘッドホンのままで、テスト通話や入力メーターを確認してください。

| アプリ | 設定する場所 | 選ぶもの |
| --- | --- | --- |
| Microsoft Teams | 設定 → デバイス → マイク | マイク (SumiMic) |
| Discord | ユーザー設定 → 音声・ビデオ → 入力デバイス | マイク (SumiMic) |

「仮想マイクの使用待ち」と表示されたら、通話アプリで **SumiMic** を選びます。「USBip」は接続用ソフトの名前です。マイクの一覧に SumiMic が出てこないときは、SumiMic の画面で「デバイスを再検出」を押し、通話アプリの一覧を開き直します。[接続手順とトラブル対処](GUIDE.md#connect)

![SumiMic の操作画面例。左でマイクと出力先、右でフィルターを選び、下のボタンでマイクをオンにします](docs/SumiMic.png)

<a id="filters"></a>
<a id="overlap"></a>

## どのフィルターを選ぶ？

**自分のマイクで試すには**　マイクをオフにしてヘッドホンをつけ、「4秒録音して試聴」を押して普段の声で話します。語尾が途切れないか、黙ったときに周りの音が残らないかを確認してください。

- **周りの話し声が気になる**　初期設定の「自分の声だけを残す」で始めます。「重なり対策なし」でも、登録した声を取り出す標準モデルが働きます。
- **同時に話すと相手の声が混ざる**　「重なり対策　多人数AI」を試します。マイクをオフにして「4秒録音して比較」を押すと、自分の録音を **標準 → 多人数AI** の順に聴けます。[比較の手順](GUIDE.md#overlap)
- **打鍵音や空調音が気になる**　「環境音を抑える」をオンにします。話し声も抑えたいときは[両方をオン](docs/SumiMic-both.png)にします。環境音だけなら「自分の声だけを残す」のチェックを外します。
- **声量にばらつきがある**　初期設定の「音量を自動調整」をオンにしたまま、出力音量100%から試します。
- **加工せずに使う**　「フィルターをオフ」を押すと、自動調整も止まり周囲の音がそのまま届きます。「フィルターを戻す」で元の設定に戻せます。

**聞かせたくない会話があるときは通話をミュートしてください。** 似た声や大きな声が残ったり、自分の声が途切れたりすることがあります。

<a id="resume"></a>

**送信中に × で閉じてもマイクはオンのままです。** 次回の起動時もオフにするには、終了前に「マイクをオフにする」を押します。[自動再開の設定](GUIDE.md#resume)

<a id="update"></a>

## 更新と詳しい設定

v0.7.14 からは、通話を終えて「アップデート」→「更新して再起動」を選びます。v0.7.13 以前はトレイから終了し、上のインストーラーで上書きしてください。[更新手順](GUIDE.md#settings) · [リリースノート](https://github.com/tsuyoshi-otake/sumi-mic/releases/tag/v0.7.15)

<a id="gpu"></a>

対応 GPU がある場合は初期設定で GPU を使用します。Windows 実機での GPU 処理と、Teams・Discord での通話は未検証です。[検証結果と制限](VERIFICATION.md#gpu-015)

<a id="テスト"></a>

[詳細ガイド](GUIDE.md) · [声の保存と削除](GUIDE.md#声の登録と保存) · [GPU の選択](GUIDE.md#gpu) · [ビルドとテスト](GUIDE.md#build) · [ライブラリとモデルの出典](licenses/THIRD-PARTY.txt)
