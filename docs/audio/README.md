# フィルター別の音声デモ

[← SumiMic の使い方](../../README.md)　·　[両方オン](#combined)　·　[音量を自動調整](#volume)　·　[素材と比較条件](SOURCES.md)

**[▶ 波形を見ながら9場面を聴き比べる（2分28秒）](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@fdba0081d1856aa8771246c44c072be38d2d1798/docs/video/filters.mp4)**　[動画の場面一覧](../video/README.md#filters)

**下の表の音声はどれも「処理前 → 0.7秒の無音 → 処理後」の順に再生します。** 同じ行の録音は共通です。まずは同じ行の「環境音」と「標準」を聴くと、どの音を抑えるかが分かります。音声は [GitHub 上の MP3](https://github.com/tsuyoshi-otake/sumi-mic/tree/main/docs/audio) を jsDelivr 経由で再生します。ダウンロードされた場合はそのファイルを開いてください。

## 片方だけオン

- **環境音**は「環境音を抑える」（DPDFNet2）だけを使います。声の登録は不要です。
- **標準・従来・多人数AI** は「自分の声だけを残す」の設定です。標準は「重なり対策なし」（VoxLock v2）、従来は標準に声の高さを使った補正を加えたもの、多人数AI は VoxLock Multi-talker です。

| 場面と残したい声 | 環境音 | 標準 | 従来 | 多人数AI |
| --- | --- | --- | --- | --- |
| キーボードと「小型バス」 | [▶ 環境音](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/keys-noise.mp3) | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/keys-standard.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/keys-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/keys-multi.mp3) |
| 掃除機と「観光の目玉」 | [▶ 環境音](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/vacuum-noise.mp3) | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/vacuum-standard.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/vacuum-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/vacuum-multi.mp3) |
| 日本語の二人。「極夜」を残す | [▶ 環境音](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/voices-noise.mp3) | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/voices-standard.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/voices-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/voices-multi.mp3) |
| 子どもの数読みと「観光の目玉」 | [▶ 環境音](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/interrupt-noise.mp3) | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/interrupt-standard.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/interrupt-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/interrupt-multi.mp3) |
| 女性と子ども。「Too long」を残す | [▶ 環境音](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/woman-noise.mp3) | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/woman-standard.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/woman-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/woman-multi.mp3) |
| 子ども二人。数字を読む子を登録 | [▶ 環境音](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/count-noise.mp3) | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/count-standard.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/count-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/count-multi.mp3) |
| 同じ二人。質問する子を登録 | [▶ 環境音](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/count-noise.mp3) | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/swap-standard.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/swap-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/swap-multi.mp3) |
| 「I like ice skating」を残す（難しい例） | [▶ 環境音](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/similar-noise.mp3) | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/similar-standard.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/similar-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/similar-multi.mp3) |
| 子どもの声・打鍵音・掃除機と「極夜」 | [▶ 環境音](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/room-noise.mp3) | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/room-standard.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/room-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/room-multi.mp3) |

### 聴きどころ

- **打鍵音と話し声の違い**　キーボードの行では話し終わった後のカタカタ音、日本語の二人の行では「小型バス」という別の人の声に注目してください。
- **子ども二人の声を入れ替える**　数字を読む子と「Does John like the biscuit?」と質問する子の行は、登録した声だけが違います。標準では質問する子を登録しても数字が強く残ります。多人数AI では質問が聞き取りやすくなりますが、数字も一部残ります。環境音だけの列は登録を使わないため同じファイルです。
- **分離が難しい例**　「I like ice skating」と「Layla loves Japan」が重なると、多人数AI でも両方の声が聞こえます。自分の声が小さくなっていないかも確認してください。

<a id="combined"></a>

## 両方オン

「自分の声だけを残す」で登録した声を取り出し、「環境音を抑える」で打鍵音などを抑えます。**「子どもの声・打鍵音・掃除機」の行**で、声の重なりと背後の音がどう変わるかを聴けます。

| 場面と残したい声 | 標準＋環境音 | 従来＋環境音 | 多人数AI＋環境音 |
| --- | --- | --- | --- |
| キーボードと「小型バス」 | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/keys-both.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/keys-both-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/keys-both-multi.mp3) |
| 掃除機と「観光の目玉」 | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/vacuum-both.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/vacuum-both-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/vacuum-both-multi.mp3) |
| 日本語の二人。「極夜」を残す | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/voices-both.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/voices-both-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/voices-both-multi.mp3) |
| 子どもの数読みと「観光の目玉」 | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/interrupt-both.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/interrupt-both-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/interrupt-both-multi.mp3) |
| 女性と子ども。「Too long」を残す | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/woman-both.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/woman-both-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/woman-both-multi.mp3) |
| 子ども二人。数字を読む子を登録 | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/count-both.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/count-both-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/count-both-multi.mp3) |
| 同じ二人。質問する子を登録 | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/swap-both.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/swap-both-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/swap-both-multi.mp3) |
| 「I like ice skating」を残す（難しい例） | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/similar-both.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/similar-both-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/similar-both-multi.mp3) |
| 子どもの声・打鍵音・掃除機と「極夜」 | [▶ 標準](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/room-both.mp3) | [▶ 従来](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/room-both-focus.mp3) | [▶ 多人数AI](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/room-both-multi.mp3) |

<a id="volume"></a>

## 音量を自動調整

[▶ 小さな声と大きな声を比べる（約15秒）](https://cdn.jsdelivr.net/gh/tsuyoshi-otake/sumi-mic@61d6b67353425f06353a9844e9525faa2a814875/docs/audio/levels-auto.mp3)

「いずれも快適で頑丈な小型バスです」という同じ文が4回流れます。最初の2回は自動調整オフ、後の2回はオンです。**2回目の声が大きいので、小さめの音量で再生してください。**

この例以外では、フィルターの効果を聴けるように自動音量調整をオフにしました。アプリの初期設定はオンです。

[自分のマイクで標準と多人数AIを比べる](../../GUIDE.md#overlap)　·　[音源の出典・加工・測定条件](SOURCES.md)
