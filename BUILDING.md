# Building Rat Speak 0.1.0

Author: Madara. MIT license. The source in `src/` is byte-for-byte the frozen source corresponding to the approved release.

The downloadable release ZIP is already built. Building is optional and must not be used to regenerate a package for this publication.

Use the .NET SDK and a legally installed Windows x64 Rat Game, Steam build 27255890, with BepInEx 5.4.23.5 (Mono). Game/Unity/Dissonance/FMOD assemblies and BepInEx/Harmony are read-only external references. They are not distributed here. The projects target netstandard2.1 and use no substitute game assemblies.

From the repository root, replace the example game directory with your installation:

```powershell
dotnet build "src/RatSpeak.csproj" --configuration Release "-p:GameRoot=D:\Games\Rat Game"
```

Output is under the project's `bin/Release/netstandard2.1/` directory. Keep proprietary references, logs, configurations, bans, symbols, caches, `bin/` and `obj/` out of commits and distribution packages. Compatibility guards intentionally require the supported game and mod identities. A local build can have a different identity and is not a substitute for the approved public pair.

The approved package and checksum are under `releases/v0.1.0/`. The prepared publication descriptions and release settings are stored there. Native game assets are used only from the installed game at runtime. AI assistance is disclosed in `AI-USAGE-DISCLOSURE.txt`.
