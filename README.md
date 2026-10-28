# Harry's Pit Box: measurement core

The open-source part of [Harry's Pit Box](https://harryspitbox.com), a setup and driving coach for iRacing. This is
the code that measures: it reads iRacing's `.ibt` telemetry files and works out what the car did. The setup advice,
Harry's wording and the desktop app are separate and not in this repo.

No AI is involved in any of it. It's measurement and plain rules, and you can read every one of them here.

## What's in it

- **Telemetry** (`Telemetry/`): reading `.ibt` files (the header, the session info with the full garage setup, every
  channel at 60 Hz), and a privacy scrub that blanks every driver's name and member ID in a copy of a run.
- **Laps and corners** (`Analysis/Laps.cs`, `RunAnalysis.cs`): which laps are clean (not out laps, not off track, no
  contact, not a spin), where the corners are (from the car's path), and each corner split into entry, middle and exit.
- **Balance** (`RunAnalysis.cs`): an understeer angle per corner phase, from steering angle, steering ratio, yaw rate,
  speed and wheelbase. Positive is tight, negative is loose.
- **Slides** (`RunAnalysis.Moments`): how far the rear stepped out on each lap, against the run's own typical lap.
- **Comparing runs** (`Compare.cs`, `Consistency.cs`, `RunTrend.cs`): whether a change between two runs is bigger than
  the lap-to-lap noise, whether laps were steady enough to judge a setup change, and how the car changed from the
  start of a long run to the end.
- **Laps against laps** (`LapTrace.cs`): laps on a common distance grid, the ideal lap (the fastest on-track piece of
  each part of the lap), where the car left the track (`OffTrack.cs`), and upshifts against the shift light (`Shifts.cs`).
- **Track outlines** (`Tracks/`): OpenStreetMap outlines for 100+ ovals and road courses, matched to the car's GPS, and
  the track's own corner names. Built by `tools/TrackOutlines`.

## Build and test

.NET 10. `dotnet test HarrysPitBox.Core.slnx`. Most tests check results on real runs; they skip when the files
aren't there. Point `SETUPCOACH_TELEMETRY` at a folder of `.ibt` files to run them.

## Licence

[MPL-2.0](LICENSE): use it in anything, open or closed, free or paid. If you change these files, publish your changes
to them. The track outlines in `Tracks/Data` are © OpenStreetMap contributors, under the
[ODbL](src/HarrysPitBox.Measure/Tracks/Data/LICENSE.txt).

Issues and pull requests are welcome.
