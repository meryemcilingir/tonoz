# Media

The product video and the README GIFs (task 2.14). They are not edited by hand: the manual **Media** workflow
(`.github/workflows/media.yml`) builds the images of the commit, starts the hosted demo's own stack
(`deploy/compose.production.yml` + `deploy/compose.demo.yml`, the Demo environment), and
`frontend/tools/media/record-demo.mjs` drives one visitor's sandbox like a real user, records it and encodes the files.
The workflow then opens a pull request with them.

| File | What |
|---|---|
| `product-video.mp4` | The product video, about 60–100 s (v0.4: 91 s, the automation scene before the end card), H.264, no audio, under 8 MB |
| `product-video-poster.jpg` | Its poster (the concierge's confirmation card on the phone beside the request queue) |
| `product-video.en.vtt` | The video's captions as WebVTT, on the video's time line |
| `automation.gif` | v0.4: a rule from the template "VIP check-in → welcome amenities", tested on the last 30 days and switched on; a VIP checks in and the amenities request is marked "Created by automation" |
| `concierge.gif` | v0.3: the AI concierge — the opt-in, a question answered from the hotel's information, two towels confirmed on the card and in the queue at once |
| `concierge-handover.gif` | v0.3: an unknown question — "I don't know" and the handover to reception, in the queue at once |
| `guest-recovery.gif` | v0.3: a repeated, unhappy complaint past its SLA; the recovery case reaches the general manager, who sees why and records a gesture |
| `guest-request.gif`, `room-service.gif`, `live-sync.gif` | v0.2 (release 3.13): guest request and escalation, room service with an allergy, live sync — kept, no longer re-recorded |

The storyline (v0.3, release 4.9): (a) Command Center overview as the general manager; (b) the AI concierge on the
guest's phone beside the general manager's request queue — the opt-in card first, a question answered from the
knowledge base, a request carried out only by the tap on Confirm, an unknown question handed over to reception (the
simulated provider plays the concierge); (c) guest recovery — the broken air conditioning reported, the Hotel Day
Simulator runs the hotel's clock at 60× past the SLA (the wait is cut out), the guest writes again, unhappy, and the
case reaches the general manager; (d) the end card. Captions are one line each in the app's design tokens (no
voice-over); the WebVTT file carries the same lines.

Every scene waits for what the viewer is meant to see and fails the run otherwise, before anything is encoded; the
files are written only when every scene passed and the size budgets hold (MP4 < 8 MB, each GIF < 3 MB).
