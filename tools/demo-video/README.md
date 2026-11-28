# Demo video

The ~80-second demo of Modal: the real app used by hand (recorded headlessly, frame by frame), framed and zoomed,
with captions and a soundtrack made in code. Discover only shows the website's public-domain projects.

From the repository root, with the website folder next to it and `<dir>` any empty folder:

```powershell
$free = "$env:USERPROFILE\Modal Launcher Website\tools\free-content.json"
dotnet build tools/Modal.Snapshots
dotnet tools/Modal.Snapshots/bin/Debug/net8.0/Modal.Snapshots.dll <dir> --demo record --free $free   # ~11 min
python -I tools/demo-video/soundtrack.py <dir>                                                      # ~1 min
dotnet tools/Modal.Snapshots/bin/Debug/net8.0/Modal.Snapshots.dll <dir> --demo compose --free $free  # the MP4
```

- `--demo stills --every 15` runs the script without recording video, saving every 15th frame (to check it).
- `--demo compose --at 12.5,40` saves those moments as PNGs instead of the video.
- ffmpeg comes from `MODAL_FFMPEG`, or else the copy in `Impressive Motion Graphics\node_modules\ffmpeg-static`.
- `inspect_audio.py <wav> [<bmp>]` checks the soundtrack's levels per bar.

The story is in `tools/Modal.Snapshots/Demo/DemoVideo.cs` (bar by bar, 110 BPM), the hand in `Recorder.cs`, the
clock in `VideoClock.cs`, the picture in `Compositor.cs`, the music in `soundtrack.py`.
