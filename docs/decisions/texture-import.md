# Texture import

## 2026-12-30: test on four textures of `assets/nature`

`Bark_NormalTree`, `Bark_NormalTree_Normal`, `Leaf_Pine_C` and `Rocks_Diffuse` (2048 px) were imported lossless
without mipmaps. They will be replaced; this was a test of the settings for the art that replaces them.

Use for models' textures (`.png.import`): `compress/mode=2` (VRAM), `compress/high_quality=true` (BC7),
`mipmaps/generate=true`; for normal maps also `compress/normal_map=1`.

| Four textures together | Graphics memory | Imported files |
|---|---|---|
| lossless, no mipmaps (before) | 64 MiB | 7.4 MiB |
| VRAM, standard (BC1/BC3/BC5) | 16.1 MiB | 16.0 MiB |
| VRAM, high quality (BC7), chosen | 21.5 MiB | 21.3 MiB |

- Standard compression put pink and green bands on the rocks' smooth greys, visible close up. BC7 showed none.
- With BC7 the views of `deepwood` and `hollow` look the same as before, apart from slightly smoother distant bark.
- The files on disk grow: lossless files are packed like PNGs, VRAM files are stored as the graphics card reads them.
- Code that reads pixels (`GetImage`) must call `Decompress` first; `FoliageMeshes.Solid` already does.
- `painted_sample` draws none of these textures, so it can't show a difference.

Not done: the other textures in `assets/nature` still have the old settings. Frame times weren't measured.
