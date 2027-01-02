# Branch Notes: feat/voice-chat

## 1. Discoveries & Deviations
- Mesh WebRTC video chat already existed; voice is the same path with `getUserMedia({ video: false })`.
- "Table vs Phone" follows the device's existing role (`isScreen`): Table joins = whole room hears it; phone joins = private. No role switcher.
- `game-room.component.spec.ts` stubs `app-room-header`; new inputs/outputs must be added there.

## 2. Blockers & Risks (4a)
- Not yet tested with two real devices (mic permission, echo, TURN fallback).

## 3. Quick Wins (4b)
- Added `joinVoice` spec; stub updated.
- Offer now asks for video too, so a voice-only caller still receives cameras.
- Preserve microphone mute across a same-room rejoin, before WebRTC can attach the replacement track. Cover muted rejoin and explicit unmute with component and service tests.

## 4. Deferred Items (4c)
- Mesh topology does not scale past ~6 peers (SFU if needed).
- Let a phone user route voice via the Table device.
- Voice-activity indicator / push-to-talk.
