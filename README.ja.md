# Filmglow · 片光

[简体中文](README.md) · [English](README.en.md) · [Apple シリコン版をダウンロード](https://github.com/Axpekio-cell/Filmglow/releases/download/v1.0.0/Filmglow-1.0.0-macOS-arm64.zip)

Filmglow は、デジタル化したフィルムを一本ずつ仕上げるためのデスクトップアプリです。カメラで複写した RAW やスキャンした TIFF を取り込み、カラーネガ、白黒ネガ、リバーサルフィルムに合わせて調整できます。見本を左に固定して次のコマの色を整え、ゴミ取りやトリミングを済ませたら、写真やインデックスプリントを書き出せます。

## はじめに

Apple シリコン搭載 Mac と macOS 14 以降が必要です。[リリースページ](https://github.com/Axpekio-cell/Filmglow/releases/tag/v1.0.0)の SHA256SUMS で ZIP を確認し、展開した Filmglow.app を「アプリケーション」に移動してください。アドホック署名のみで、Apple の公証は受けていません。起動を制限される場合があります。

ロールを作成して同じ形式の画像を追加し、ダブルクリックで現像画面を開きます。解析範囲にパーフォレーションや隣のコマが入らないように調整してください。共有前に色空間と EXIF を確認してください。

既存のプロジェクトと原版は事前にバックアップしてください。従来の Pianguang の保存先を引き継ぎます。Resolve の LUT 6 点と DeepWB のモデルは同梱していません。以前の仕上がりを再現する場合は、利用権のある同じ LUT を元の名前で `~/Library/Application Support/Pianguang/Data/luts/` に入れ、再起動後に確認してください。

## 謝辞とライセンス

[Open-Revelare](https://github.com/Toshihiko-Lin/Open-Revelare) をベースにした独立プロジェクトです。ゴミ取り機能の開発元である [PURE Neg](https://github.com/easonzhangbin/PURENeg) と [film-dust](https://github.com/magholmes/film-dust) に感謝します。[GPL v3](LICENSE) · [配布内容](NOTICE.md) · [第三者のライセンス](THIRD_PARTY_NOTICES.txt) · [ビルド手順](README.md#从源码构建)
