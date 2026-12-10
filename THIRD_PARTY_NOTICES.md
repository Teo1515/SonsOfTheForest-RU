# Third-party notices / Сторонние компоненты — Sons of the Forest RU 0.5.5

The project's own code (setup program, mods, tests) is MIT © 2026 TEO ([LICENSE](LICENSE)); the MIT license covers only that code.

## Inside `SonsOfTheForestRU_Setup.exe` (self-contained)
| Component | License | Notes |
|---|---|---|
| .NET 6 runtime + WPF (Microsoft) | MIT, © .NET Foundation and Contributors | self-contained single-file build |
| AssetsTools.NET 3.0.6, AssetsTools.NET.Texture 3.0.6 | MIT | read-only access to Unity textures / video clips of the user's own game |
| `classdata.tpk` (Unity class database used by AssetsTools.NET) | MIT | embedded resource |
| AssetRipper.TextureDecoder 1.3.0 | MIT | texture decoding |
| StbImageSharp 2.27, StbImageWriteSharp 1.16 | public domain (StbSharp ports of the stb libraries) | image decode / encode |
| System.Security.Cryptography.ProtectedData 6.0.0, System.Drawing.Common 6.0.0 | MIT (Microsoft) | Windows DPAPI, image helpers |

## Downloaded by the setup program from official releases (not redistributed by this project)
| Component | License | When |
|---|---|---|
| RedLoader 0.8.6 (github.com/ToniMacaroni/RedLoader) | LGPL-2.1 | when missing, after the user agrees; SHA-256 checked |
| DirectXTex `texconv.exe` (github.com/microsoft/DirectXTex) | MIT | only for building localized textures locally; SHA-256 checked |
| FFmpeg, LGPL build (github.com/BtbN/FFmpeg-Builds `win64-lgpl`) | LGPL-2.1+ | only for building localized videos locally; called as an external program; SHA-256 checked |

## Used at runtime from the game / RedLoader (not distributed)
| Component | License | Notes |
|---|---|---|
| HarmonyX (with RedLoader) | MIT | method patching |
| Il2CppInterop, SonsSdk (with RedLoader) | LGPL | interop |
| FMOD Studio API (in the game) | proprietary (Firelight Technologies) | called through the game's own libraries only |

## Content (not part of the public releases)
- **AI voice-over**: generated with **Fish Audio S2-Pro** ("Built with Fish Audio"); the model weights are under the Fish Audio
  Research License (non-commercial). Voices are modeled on the game characters' voices — not published until distribution rights
  are confirmed.
- **Localized textures and videos**: derived from Endnight Games' material — not published until distribution rights are confirmed.

## Trademarks
*Sons of the Forest* is a trademark of Endnight Games. Steam is a trademark of Valve Corporation. FMOD is a trademark of Firelight
Technologies. Fish Audio is a trademark of its owner. This unofficial fan-made project is not affiliated with or endorsed by any of them.
