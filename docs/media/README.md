# Media

The product video and the README GIFs (task 2.14). They are not edited by hand: the manual **Media** workflow
(`.github/workflows/media.yml`) builds the images of the commit, starts the hosted demo's own stack
(`deploy/compose.production.yml` + `deploy/compose.demo.yml`, the Demo environment), and
`frontend/tools/media/record-demo.mjs` drives one visitor's sandbox like a real user, records it and encodes the files.
The workflow then opens a pull request with them.

| File | What |
|---|---|
| `product-video.mp4` | The product video, about 60–90 s, H.264, no audio, under 8 MB |
| `product-video-poster.jpg` | Its poster (live sync: the room in Cleaning on the phone and on the board) |
| `product-video.en.vtt` | The video's captions as WebVTT, on the video's time line |
| `live-sync.gif` | The housekeeper cleans a room on the phone; the front desk's Room Board follows without a reload |
| `check-in.gif` | A check-in from the arrivals list to the assigned room |
| `night-audit.gif` | The night audit closes the day and advances the business date |

The storyline: (a) Command Center overview as the general manager; (b) live sync — the housekeeper's phone is a second
browser context, recorded beside the receptionist's board; (c) a check-in; (d) the night audit as the front office
manager. Captions are one line each in the app's design tokens (no voice-over); the WebVTT file carries the same lines.

Every scene waits for what the viewer is meant to see and fails the run otherwise, before anything is encoded; the
files are written only when every scene passed and the size budgets hold (MP4 < 8 MB, each GIF < 3 MB).
