# Third-party components

Shabpa's own code is under the MIT license (see `LICENSE`). It ships with these components, each under its own license:

| Component | Used for | License |
|---|---|---|
| [WinDivert 2.2.2](https://github.com/basil00/WinDivert) (`WinDivert.dll`, `WinDivert64.sys`, unmodified official release `WinDivert-2.2.2-A.zip`) | per-app download/upload limits | LGPL-3.0 or GPL-2.0, see `src/Shabpa/Native/WinDivert-LICENSE.txt` |
| [RNNoise 0.1.1](https://github.com/xiph/rnnoise) (`rnnoise.dll`, built from the release source, see `tools/rnnoise/`) | live microphone noise suppression | BSD-3-Clause, see `src/Shabpa/Native/rnnoise-LICENSE.txt` |
| [Open-Meteo](https://open-meteo.com) (web service, no code included) | weather page | CC BY 4.0 data, free for non-commercial use; attribution shown in the app |
| [LibreHardwareMonitorLib 0.9.6](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (NuGet package, unmodified) | optional advanced sensors: CPU temperature, CPU fan, any-brand graphics-card readings | MPL-2.0 |
| [Vazirmatn](https://github.com/rastikerdar/vazirmatn) by Saber Rastikerdar | Persian UI font | SIL Open Font License 1.1, see https://openfontlicense.org |
| [Microsoft.Diagnostics.Tracing.TraceEvent](https://github.com/microsoft/perfview) and its dependencies (NuGet) | per-app network statistics (ETW) | MIT |
| [Microsoft.Diagnostics.Runtime (ClrMD) 4.2.751201](https://github.com/microsoft/clrmd) (NuGet) | when the window stops answering for 3+ seconds, writes the method names of the window thread's stack to the local log (once per 10 minutes at most; nothing is sent anywhere) | MIT |
| [.NET](https://github.com/dotnet/runtime) / WPF | runtime and UI | MIT |
| [Joe_hackney, Cozy Christmas living room video](https://pixabay.com/videos/christmas-christmas-tree-fireplace-191902/) | Adapted in-app Christmas motion theme | [Pixabay Content License](https://pixabay.com/service/license-summary/), not standalone stock distribution |
| [CIMA Photo & Film, A snowy night](https://www.pexels.com/video/a-snowy-night-6470375/) | Adapted in-app Snowfall motion theme | [Pexels License](https://www.pexels.com/license/), not standalone stock distribution |
| [Casey Whalen, Downpour in Forest](https://www.pexels.com/video/downpour-in-forest-13446069/) | Adapted in-app Storm video | [Pexels License](https://www.pexels.com/license/), not standalone stock distribution |
| [Ankittt Bhattacharjee, Swaying Trees and Plants Due to Strong Rain and Wind](https://www.pexels.com/video/swaying-trees-and-plants-due-to-strong-rain-and-wind-6108100/) | Adapted in-app Tropical Storm video | [Pexels License](https://www.pexels.com/license/), not standalone stock distribution |
| [Luz Calor Som, The milky is seen in the sky above a lake](https://www.pexels.com/video/the-milky-is-seen-in-the-sky-above-a-lake-9341049/) | Adapted in-app Galaxy video | [Pexels License](https://www.pexels.com/license/), not standalone stock distribution |
| [Andrew Kota, Smoke the cabin chimney](https://www.pexels.com/video/smoke-the-cabin-chimney-5950037/) | Adapted in-app Forest Cabin video | [Pexels License](https://www.pexels.com/license/), not standalone stock distribution |
| [Pixabay via Pexels, Video of Satellite in Orbit](https://www.pexels.com/video/video-of-satellite-in-orbit-854277/) | Adapted in-app Space Station video | CC0 (as listed by Pexels) |
| [Matthias Groeneveld, Tree Branches with Pink Flowers Swaying in the Wind](https://www.pexels.com/video/tree-branches-with-pink-flowers-swaying-in-the-wind-11959763/) | Adapted in-app Cherry Blossom video | [Pexels License](https://www.pexels.com/license/), not standalone stock distribution |

| [JoelFazhari, Rainy post-apocalyptic city street](https://pixabay.com/videos/rain-city-abandoned-street-car-147176/) | Adapted fictional in-app Apocalypse video | [Pixabay Content License](https://pixabay.com/service/license-summary/), not standalone stock distribution |

| [Alex Mesel, Time Lapse of Shooting Stars on a Clear Night Sky](https://www.pexels.com/video/time-lapse-of-shooting-stars-on-a-clear-night-sky-11773144/) | Adapted in-app Meteor shower video | [Pexels License](https://www.pexels.com/license/), not standalone stock distribution |

| [MJ RAHNAMA, Tomb of Cyrus the Great under a Bright Blue Sky](https://www.pexels.com/photo/tomb-of-cyrus-the-great-under-a-bright-blue-sky-40640487/) | Cropped in-app static Cyrus theme | [Pexels License](https://www.pexels.com/license/), not standalone stock distribution |

| [Tom Fisk, Fog over Lake](https://www.pexels.com/video/fog-over-lake-14067717/) | Adapted in-app Misty morning theme | [Pexels License](https://www.pexels.com/license/), not standalone stock distribution |

| [Colin Jones, Colorful Abstract Light Animation Loop](https://www.pexels.com/video/colorful-abstract-light-animation-loop-35405764/) | Adapted in-app Prism animation | [Pexels License](https://www.pexels.com/license/), not standalone stock distribution |

| [Dan Cristian Pădureț, Slow Motion Footage of Liquid Paint](https://www.pexels.com/video/slow-motion-footage-of-liquid-paint-4508069/) | Adapted in-app Ink wash motion background | [Pexels License](https://www.pexels.com/license/), not standalone stock distribution |

| [Aleks BM, Burning Firewood To Ashes](https://www.pexels.com/video/burning-firewood-to-ashes-5197737/) | Adapted in-app Embers motion theme | [Pexels License](https://www.pexels.com/license/), not standalone stock distribution |

| [Sina Bahar, Mosaic on a Wall in Mosque](https://www.pexels.com/photo/mosaic-on-a-wall-in-mosque-13295915/) | Cropped high-resolution in-app static Tilework backdrop | [Pexels License](https://www.pexels.com/license/), not standalone stock distribution |

| [MT_Media, Overgrown jungle house with fireflies](https://pixabay.com/videos/tropical-forest-jungle-house-251615/) | Adapted fictional in-app Fireflies motion backdrop | [Pixabay Content License](https://pixabay.com/service/license-summary/), not standalone stock distribution |

WinDivert is loaded dynamically and is not modified; you may replace `WinDivert.dll` / `WinDivert64.sys` with your own build of the same version.

## 7-Zip LZMA SDK

The optional lossless installer compression and decoder use parts of Igor Pavlov's 7-Zip LZMA SDK 26.06, distributed in the public domain. Source: https://www.7-zip.org/sdk.html. Local integration is in `src/Setup/LzmaSdk`.
