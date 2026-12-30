# 音声デモの出典と作り方

[フィルター別に聴く](README.md) · [SumiMic の使い方](../../README.md)

## 素材と利用条件

公開されている読み上げ音声と効果音から作ったデモです。SumiMic の利用者の録音は使っていません。

- **日本語**　Google Research / Alexis Conneau ほか、[FLEURS](https://huggingface.co/datasets/google/fleurs)（ja_jp、dev、[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)）。[論文](https://arxiv.org/abs/2205.12446)
- **英語**　Junbo Zhang、Zhiwen Zhang、Yongqing Wang、Zhiyong Yan、Qiong Song、Yukai Huang、Ke Li、Daniel Povey、Yujun Wang、[speechocean762](https://www.openslr.org/101/)（2021、[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)）。子どもと成人の区分は配布元のメタデータに従いました。
- **打鍵音**　Nmb910、[Mechanical Keyboard Typing](https://freesound.org/people/Nmb910/sounds/234923/)（[CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/)）。1秒目から使用しました。
- **掃除機音**　OpenAI の Sound で作成した合成効果音です。

このフォルダーの試聴用 MP3 は [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) で提供します。再利用する場合は SumiMic と該当素材の作者、出典、ライセンスを示し、変更を加えた場合はその旨を記載してください。アプリとモデルのライセンスについては[依存ライブラリとモデルの出典](../../licenses/THIRD-PARTY.txt)をご覧ください。

## 使用した区間

日本語の登録用音声は同じ録音の別の区間から、英語の登録用音声は同じ話者の別の発話から、それぞれ3秒を取り出しました。表の時間は元の録音の先頭からの秒数です。

| 話している内容 | FLEURS のファイル | 試聴区間 | 登録区間 |
| --- | --- | --- | --- |
| 小型バス | `7316372300104839561.wav` | 6.78–9.79 | 3.29–6.29 |
| 極夜 | `17467746604232614534.wav` | 5.57–11.09 | 2.56–5.56 |
| 観光の目玉 | `4287043993020506426.wav` | 5.73–10.67 | 1.28–4.28 |

| 英語の読み上げ | speechocean762 の発話 ID |
| --- | --- |
| Nine one five six | `000930048`、`000930050` |
| Does John like the biscuit? | `001120078`、`001120090` |
| I like ice skating | `010460053`、`010460061` |
| Layla loves Japan | `010750026`、`010750035` |
| Too long, too short | `096400012`、`096400014` |

## 比較条件

1. 元の読み上げ音声に 85 Hz のハイパスフィルターをかけ、前後の無音を短縮しました。切り出した区間の端をフェードし、音量をそろえ、必要に応じて連結して 48 kHz モノラルに変換しました。声や効果音の開始位置と音量を決めて混ぜたものが、各デモの「処理前」です。
2. [SumiMic v0.7.15](https://github.com/tsuyoshi-otake/sumi-mic/releases/tag/v0.7.15) の配布モデルと[アプリの音声処理コード](../../src/Core)を使い、同じ入力を CPU で処理しました。出力音量は100%、自動音量調整はオフです。話者抽出は標準の80 ms、環境音除去は強さ100%です。両方オンでは話者抽出の後に環境音を抑えます。
3. 音量調整の例だけは「環境音を抑える」の強さを0%にして、自動音量調整のオフとオンを比較しました。同じ文を18 dBの差で2回並べています。前半と後半それぞれ3.6秒の実効値の差は、MP3変換前で18.0 dBから約9.7 dBに縮まりました。
4. フィルターによる時間のずれを補正し、処理前と処理後の間に0.7秒の無音を入れました。処理後だけ音量を上げたり、別のノイズ除去をかけたりせずに MP3 に変換しました。

短い合成シーンでの比較です。マイクの特性、部屋の反響、USBip、GPU や通話アプリの音声処理は含みません。実際の通話では結果が変わります。[より多くの話者の組み合わせでの検証結果](../../VERIFICATION.md#children)も公開しています。
