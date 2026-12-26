# Media

The product video and the README GIFs (task 2.14). They are not edited by hand: the manual **Media** workflow
(`.github/workflows/media.yml`) builds the images of the commit, starts the hosted demo's own stack
(`deploy/compose.production.yml` + `deploy/compose.demo.yml`, the Demo environment), and
`frontend/tools/media/record-demo.mjs` drives one visitor's sandbox like a real user, records it and encodes the files.
The workflow then opens a pull request with them.

| File | What |
|---|---|
| `product-video.mp4` | The product video, about 60–90 s, H.264, no audio, under 8 MB |
| `product-video-poster.jpg` | Its poster (room service: the allergy confirmation on the phone beside the kitchen display) |
| `product-video.en.vtt` | The video's captions as WebVTT, on the video's time line |
| `guest-request.gif` | The guest app from the check-in QR, a request in the maintenance queue at once, its escalation after the SLA |
| `room-service.gif` | An order with the guest's allergy marked and confirmed; the kitchen display live; the phone follows |
| `live-sync.gif` | The housekeeper cleans a room on the phone; the front desk's Room Board follows without a reload |

The storyline (v0.2, release 3.13): (a) Command Center overview as the general manager; (b) guest request — the demo
guest's check-in QR opens the guest app (a phone context of its own, on the guest app's origin), the request appears in
the maintenance supervisor's queue at once, the Hotel Day Simulator runs the hotel's clock at 60× until it escalates
(the wait is cut out); (c) room service with the guest's recorded allergy, beside the kitchen display; (d) live sync —
the housekeeper's phone beside the receptionist's board; (e) the end card. Captions are one line each in the app's design tokens (no voice-over); the WebVTT file carries the same lines.

Every scene waits for what the viewer is meant to see and fails the run otherwise, before anything is encoded; the
files are written only when every scene passed and the size budgets hold (MP4 < 8 MB, each GIF < 3 MB).
