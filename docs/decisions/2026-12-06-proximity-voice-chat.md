# Decision: proximity voice chat is a separate, later project

Date: 2026-12-06
Status: deferred (accepted as feasible, not scheduled)

## Context
The F10 menu overhaul removes text chat: players are assumed to be in a voice call together.
Proximity voice in game came up as a fun replacement for players who aren't.

## Decision
Not part of the menu overhaul. Its own design and release later, because it changes the protocol.

## Feasibility (checked against the code, 2026-12-06)
Doable with no new native code:
- Capture: Windows `waveIn` through P/Invoke (winmm.dll), 16 kHz mono, 20 ms frames. Works under .NET 4.8 and ScriptHookRDR2DotNet.
  Windows needs "Let desktop apps access your microphone" on.
- Codec: Opus through Concentus (pure managed C#, MIT), about 16 kbps per speaker. One extra DLL, or merged into RDR2Coop.dll.
- Transport: the existing UDP link (`src/Net/ServerLink.cs`, background receiver thread) carries a new unreliable voice message;
  `server/relay.py` forwards it. That changes `Protocol.Version` and relay `VERSION` together (splits players by version).
- Playback: one `waveOut` stream per speaker plus a small jitter buffer; volume and left/right pan computed each game tick from
  the distance and direction between your ped and their stand-in, silent beyond about 30-50 m.
- Controls: push-to-talk key (default), optional voice activation, per-partner mute, a volume setting.

Bandwidth for 4 players is about 50 kbps per player down, fine for the relay.

## Risks
- Echo from players on speakers (no echo cancellation without a native library).
- Jitter and packet loss on hole-punched or relayed links.
- Audio threads must never call game natives (the ServerLink thread rule applies).

## When picked up
Start with brainstorming; ask before the protocol bump (AGENTS.md › Protocol).
