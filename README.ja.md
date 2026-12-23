# Filmglow · 片光

[简体中文](README.md) · [English](README.en.md) · [Apple シリコン版をダウンロード](https://github.com/Axpekio-cell/Filmglow/releases/download/v1.0.0/Filmglow-1.0.0-macOS-arm64.zip)

Filmglow は、デジタル化したフィルムを一本ずつ仕上げるためのデスクトップアプリです。カメラで複写した RAW やスキャンした TIFF を取り込み、カラーネガ、白黒ネガ、リバーサルフィルムに合わせて調整できます。見本を左に固定して次のコマの色を整え、ゴミ取りやトリミングを済ませたら、写真やインデックスプリントを書き出せます。

## 写真選びからインデックスプリントまで

「海辺の夏」の12コマで、Filmglow の使い方を紹介します。画面とインデックスプリントは実際に Filmglow で出力したものです。写真は AI で生成し、ロール情報には架空のデータを使用しています。

**ライブラリ**　左側でロールを選ぶと、右側に全コマが並びます。1コマ目の灯台をダブルクリックして現像画面を開きます。

[![Filmglow のライブラリ。左にロール一覧、右に海辺の写真12コマ](docs/showcase/gallery-ja.webp)](docs/showcase/gallery-ja.webp)

**現像**　ヒストグラムを見ながら、コントラストや彩度、プリンターライトを調整します。下のフィルムストリップでコマを切り替えたり、見本の写真を固定して見比べたりできます。

[![赤い灯台の現像画面。右にヒストグラムと CMYD の調整ボタン、下にフィルムストリップ](docs/showcase/edit-ja.webp)](docs/showcase/edit-ja.webp)

**インデックスプリント**　灯台から海沿いを走る列車、夕暮れの海までを一枚に。コマ番号のほか、用紙の下部にロール番号、フィルム、カメラ、現像所などが入ります。

[![「海辺の夏」のインデックスプリント。全12コマを3段に配置し、下部に日本語でロール情報を表示](docs/showcase/sheet-ja.webp)](docs/showcase/sheet-ja.webp)

## はじめに

Apple シリコン搭載 Mac と macOS 14 以降が必要です。[リリースページ](https://github.com/Axpekio-cell/Filmglow/releases/tag/v1.0.0)の SHA256SUMS で ZIP を確認し、展開した Filmglow.app を「アプリケーション」に移動してください。アドホック署名のみで、Apple の公証は受けていません。起動を制限される場合があります。

ロールを作成して同じ形式の画像を追加し、ダブルクリックで現像画面を開きます。解析範囲にパーフォレーションや隣のコマが入らないように調整してください。共有前に色空間と EXIF を確認してください。

既存のプロジェクトと原版は事前にバックアップしてください。従来の Pianguang の保存先を引き継ぎます。Resolve の LUT 6 点と DeepWB のモデルは同梱していません。以前の仕上がりを再現する場合は、利用権のある同じ LUT を元の名前で `~/Library/Application Support/Pianguang/Data/luts/` に入れ、再起動後に確認してください。

## 謝辞とライセンス

[Open-Revelare](https://github.com/Toshihiko-Lin/Open-Revelare) をベースにした独立プロジェクトです。ゴミ取り機能の開発元である [PURE Neg](https://github.com/easonzhangbin/PURENeg) と [film-dust](https://github.com/magholmes/film-dust) に感謝します。[GPL v3](LICENSE) · [配布内容](NOTICE.md) · [第三者のライセンス](THIRD_PARTY_NOTICES.txt) · [ビルド手順](README.md#从源码构建)
