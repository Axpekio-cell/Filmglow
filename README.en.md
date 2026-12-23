# Filmglow · 片光

[简体中文](README.md) · [日本語](README.ja.md) · [Download for Apple silicon](https://github.com/Axpekio-cell/Filmglow/releases/download/v1.0.0/Filmglow-1.0.0-macOS-arm64.zip)

Filmglow is a desktop darkroom for digitized film. Import RAW captures or TIFF scans by roll, calibrate color or black-and-white negatives, or work directly on slides. Pin a reference frame while grading the next one. Review dust, adjust printer lights and composition, then export individual frames or a contact sheet.

## From first frame to contact sheet

Follow a 12-frame roll called *Coastal Summer* through Filmglow. The screenshots and contact sheet come from the app. The photos are AI-generated and the roll details are fictional.

**Library** · Choose a roll on the left to see every frame on the right. Double-click the lighthouse in frame 01 to open it in Develop.

[![Filmglow Library with a roll list beside a grid of 12 coastal photographs](docs/showcase/gallery-en.webp)](docs/showcase/gallery-en.webp)

**Develop** · Watch the histogram as you adjust contrast, saturation and CMYD printer lights. Use the filmstrip to move between frames or pin a reference for a side-by-side comparison.

[![Red lighthouse in Develop, with the histogram and printer lights on the right and a filmstrip below](docs/showcase/edit-en.webp)](docs/showcase/edit-en.webp)

**Contact sheet** · See the lighthouse, coastal train and sunset on one page. Frame numbers make it easy to find a favorite again, and the footer records the roll number, film, camera and lab.

[![Coastal Summer contact sheet with 12 numbered photographs in three rows and roll details in English](docs/showcase/sheet-en.webp)](docs/showcase/sheet-en.webp)

## Getting started

Use macOS 14 or later on an Apple silicon Mac. Verify the ZIP against [SHA256SUMS](https://github.com/Axpekio-cell/Filmglow/releases/tag/v1.0.0), extract it and move Filmglow.app to Applications. This self-contained build is ad hoc signed and has no Apple notarization. macOS may block launch. Verify the source before opening it.

Create a roll, add files of one input type, then double-click a frame to edit. Keep the analysis box clear of sprockets and neighboring frames. Check the output profile and EXIF before sharing. See the [first roll guide](src/OpenRevelare.Gui/Assets/docs/FIRST-ROLL.en.md).

Back up existing projects and originals first. Filmglow keeps the previous Pianguang data directories. Six Resolve film LUTs and DeepWB weights are excluded. Restore licensed LUTs under their original names in `~/Library/Application Support/Pianguang/Data/luts/` and restart to review old grades. See [model terms](models/DeepWB-NOTICE.txt).

## Credits and source

An independent [GPL-3.0-only](LICENSE) derivative of [Open-Revelare](https://github.com/Toshihiko-Lin/Open-Revelare). Thanks to [PURE Neg](https://github.com/easonzhangbin/PURENeg) and [film-dust](https://github.com/magholmes/film-dust) for dust removal. See the [distribution notice](NOTICE.md), [third-party notices](THIRD_PARTY_NOTICES.txt) and [build instructions](README.md#从源码构建).
