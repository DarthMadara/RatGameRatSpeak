# Rat Speak v0.1.0 — Public Beta

By **Madara**. Unofficial community mod; no Sokpop endorsement. MIT licensed.

Host-only voice replacement for human Versus: Rats continue to hear native speech,
while human Chefs receive native positional rat squeaks instead of rat speech.
Chef/ghost speech follows the preserved role policy. Native movement/gameplay
and voice outside eligible Versus rounds remain unchanged.
ONLY THE HOST INSTALLS RAT SPEAK. Other players do not need this mod installed;
the stock game already handles the native taunt RPC. Public Matchmaking is
optional. Rat Speak works independently and has no custom client handshake.

## Compatibility and installation

SUPPORTED ENVIRONMENT
Rat Game on Windows x64, Steam build 27255890. Tested loader: BepInEx 5.4.23.5
(x64, Mono). The game's Unity version is 6000.2.6f1. Use the exact supported game
build; compatibility guards deliberately refuse unknown native assemblies/builds.
BepInEx, Harmony and all game/Unity/Dissonance/FMOD assemblies are external
prerequisites. They are not bundled. BepInEx 6, other operating systems, other
Steam builds, modified native assemblies and other mod combinations are unverified.
Official loader project: https://github.com/BepInEx/BepInEx

With the game closed, extract `RatSpeak-0.1.0-PublicBeta.zip` into the game folder. Replace only this mod's DLL; keep configurations and bans. Back up old DLLs outside `BepInEx/plugins`. Do not install duplicate private builds. See the included install/configuration/uninstall instructions.

## Defaults and upgrade notes

CONFIGURATION AND TROUBLESHOOTING
BepInEx/config/madara.ratspeak.cfg is created/read by the host installation.
New-install defaults:
 [HostOnly]
 Enabled = false
 [Diagnostics]
 Detailed = false
 PeriodSeconds = 5
The host must explicitly enable Rat Speak through the lobby checkbox or Enabled
= true. Only eligible human Versus rounds activate voice replacement. Existing
saved values are preserved, including Enabled=true or Detailed=true from a private
test. The ZIP contains no configuration file and never resets those choices.
For troubleshooting set Detailed=true and restart normally. Startup records exact
configuration/build/patch owner identities; periodic reports expose activation,
identity/roles, routing, playback suppression, scalar activity, cues and PM/start
coordination. PeriodSeconds is clamped to 2-30 seconds; reports are bounded to
24 lines per period, with fixed-size counters/caches. Audio callbacks do not log.
No audio samples, voice content or packet payloads are recorded. Voice names in
diagnostics use salted session aliases. Logs still contain metadata; redact them
before sharing. Set Detailed=false after troubleshooting. Initialization failure
clears activation/playback state and removes Rat Speak's hooks; inspect the error
instead of weakening compatibility guards. Close the game before editing files.

SUPPORTED PAIR / PRIVATE-CANDIDATE UPGRADE
The supported public pair is Public Matchmaking 0.3.0 + Rat Speak 0.1.0.
Rat Speak 0.1.0 also accepts the exact audited PM dev.5 assembly. Unknown PM
assemblies are refused. Old Rat Speak dev.4 does not recognize rebuilt PM 0.3.0;
when upgrading both mods, replace both DLLs with the game closed before launching.
Do not disable or patch out guards. These ZIPs do not bundle or require each
other. Existing protocol, matchmaking/Community Activity/Hangout/moderation,
voice policies and local ban/config formats are preserved.

## Changes and validation

Rat Speak 0.1.0 - Public Beta
Author: Madara. MIT license. Steam build 27255890.

Promoted from the author's successfully live-tested dev.4 candidate.
Gameplay implementations, protocols, compatibility guards and safety cleanup
are frozen. Updated production versions/author/release metadata and sanitized
debug paths. Detailed diagnostics default OFF; troubleshooting options remain.
The optional PM bridge retains the dev.5 identity and adds the exact validated
PM 0.3.0 identity. MIT license is now included. No client-side mod is required.
Retains the tested AudioGenerator signature/visibility/positional binding fixes.

VALIDATION SCOPE
The author reports successful two-player live multiplayer testing on Steam build
27255890 with Public Matchmaking dev.5 and Rat Speak dev.4, including combined
operation and Rat Speak replacement with both host-Chef and remote-Chef roles.
These public rebuilds freeze those gameplay implementations. Changes are release
metadata, opt-in diagnostic logging, and the exact PM release identity added to
Rat Speak's existing compatibility guard. Final regression, native patch
initialization and coexistence checks were performed offline on these rebuilds;
the public rebuilds have not had a separate live multiplayer session.

## Known limitations and unverified scenarios

RAT SPEAK PUBLIC BETA LIMITATIONS
This is a host-controlled gameplay voice rule, not encryption, a secure voice
channel or a privacy guarantee. The host still receives/decodes speech to detect
activity. A modified host/client, buffered audio or an unverified transition can
defeat expectations of secrecy. Out-of-game voice/chat is unaffected. Tell every
participant the rule before starting; no automatic consent/notification protocol
is added. Do not use Rat Speak to protect confidential speech.
Replacement is intentionally limited to enabled, host-run human Versus rounds.
Hangout, COOP, bot-Chef rounds and non-host operation retain native voice behavior.
There is a two-second start/role grace period and conservative transition gates.
Decoded-activity thresholds and cue cadence may need testing with quiet mics,
noise, long PTT/silence, different audio devices and simultaneous speakers.
Silence/quiet signals may not trigger a squeak. Native squeaks are positional
game audio; RPC API success does not prove remote audibility. Buffered speech,
role/death/spectator changes, reconnects, missing/duplicate identities and packet
loss require broader live coverage. Native movement/gameplay remains unchanged.
The mod does not record voice or packet payloads. Detailed logs retain counters,
scalar activity levels and identity/role metadata, so inspect logs before sharing.

REMAINING MULTIPLAYER COVERAGE
The reported two-player tests do not establish exhaustive coverage of: three or
more peers; multiple simultaneous remote speakers/Chefs; reconnects, host loss,
role/death/spectator handoffs at every transition; long sessions; packet loss,
latency/network recovery; Steam outages; all maps/themes/modes/locales/resolutions;
all native invites and stock-client permutations; or unrelated mod combinations.
Expanded Lobbies, Multi-Chef and NPC/Robo Rats combinations are unverified.
Offline models/native checks are not live acceptance for these cases.

## License and disclosure

AI USAGE DISCLOSURE
Madara is the author of this unofficial community mod. OpenAI Codex assisted
programming, compatibility analysis, debugging, testing and documentation.
No AI-generated artwork or third-party asset packs are included. Native game
UI and audio are provided by the installed game and are not redistributed.
This mod is not endorsed by Sokpop. The MIT license covers this mod's code and
documentation, not Rat Game, Unity, BepInEx or other third-party components.

Asset: `RatSpeak-0.1.0-PublicBeta.zip`

SHA256: `C2A5F35CFC6C8E1ED6147199CD360A12954DBB0C36E24001D4B066062324433C`

No game assets, loader dependencies, logs, configs, bans, source, symbols or executables besides the required mod DLL are bundled.


Source code and build instructions: [BUILDING.md](BUILDING.md).
