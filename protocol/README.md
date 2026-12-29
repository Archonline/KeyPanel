# KeyPanel protocol

Planned message envelope: `{ "version": 1, "type": "command", "requestId": "uuid", "payload": { "action": "media.playPause" } }`.

Before remote control is enabled, implement authenticated pairing, encrypted transport, schema validation, replay protection, allow-listed commands, and safe release of held keys/buttons on disconnect.
