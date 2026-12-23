# Filmglow 1.0.0 · Distribution notice

Filmglow contributors modified [Open-Revelare v1.11.1](https://github.com/Toshihiko-Lin/Open-Revelare/tree/4105ad22c229f2b94369d534b5f504d6d909e55b) by Toshihiko-Lin and contributors. This independent derivative is distributed under the GNU GPL version 3, without warranty. Original copyrights and component licenses remain in effect. No upstream endorsement is implied.

Changes as of 2026-12-23 include Filmglow branding and multilingual UI, contact sheets, roll management, negative calibration, slide workflows, print controls, preview and comparison, camera capture and Apple Silicon packaging. Internal OpenRevelare names remain for compatibility. See LICENSE, THIRD_PARTY_NOTICES.txt and the [corresponding source and build scripts](https://github.com/Axpekio-cell/Filmglow/tree/v1.0.0). Native source archives accompany the [release](https://github.com/Axpekio-cell/Filmglow/releases/tag/v1.0.0).

## Dust removal

Thank you to [PURE Neg](https://github.com/easonzhangbin/PURENeg) by easonzhangbin and contributors and [film-dust](https://github.com/magholmes/film-dust) by Magnus Holmes. Filmglow uses the [Open-Revelare integration](https://github.com/Toshihiko-Lin/PURENeg/tree/cbcc9fc825ba9aaf12304c7e9524643995faf4dd) and [packaged components](https://github.com/Toshihiko-Lin/openrevelare-models/releases/tag/pureneg-cbcc9fc825ba-v1). The macOS app includes the engine sources, Core ML runtime package and [Node.js](https://github.com/nodejs/node/tree/v24.14.1) distribution with its license. See src/OpenRevelare.Gui/Assets/pureneg/licenses.txt (licenses.txt in Contents/Resources) for attribution, terms and model provenance.

## Scope

The original third-party inventory also describes optional features and other platforms. This distribution excludes DaVinci Resolve film-look LUTs, PURE Neg brand graphics and Deep White-Balance model weights. Users must obtain any optional resources under their own applicable terms. Component licenses apply separately. See LICENSES for additional notices from the .NET, graphics, image and inference packages and Contents/Runtime/licenses for native libraries. The application package is ad hoc signed and has no Apple notarization.
