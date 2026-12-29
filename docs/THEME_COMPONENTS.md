# Optional theme components
The app ships a poster and the theme's UI palette. For approved animated themes, a user-initiated download fetches the
matching data-only .shabtheme package, validates its exact pinned size and SHA-256, checks the key and each resource,
and caches only valid local playback assets. Artwork does not execute code. Downloads are never implicit; the still
poster remains available offline until a motion component is downloaded. See Assets/winter-art-credits.txt for the
individual cinematic sources and their applicable licenses.
The public source does not contain the separate motion video files. A slim build verifies all pinned remote components
before packaging the installer. To build components for a modified theme, use tools/update/build-theme-packs.py with
the approved locally staged in-app assets and update the pinned descriptors from its output. Keep existing theme IDs
and ownership semantics when updating visuals. Do not publish the original stock clips as independent media.
