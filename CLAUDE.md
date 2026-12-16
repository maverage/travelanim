# Notes for agents

This repo is **TravelAnim**, a Unity 2021.3 travel-route video tool forked from *Geographical Adventures*.

- Read `Docs/TravelAnim-Design.md` first: requirements, design decisions, conventions, code map and **current status**.
  Update its Status section (and any decision you change) in the same commit as your work.
- New code goes in `Assets/TravelAnim/` (namespace `TravelAnim`). Runtime data goes in `Assets/StreamingAssets/TravelAnim/`.
- Write `System.IO.Path`, never bare `Path`: a global `struct Path` in `Assets/Scripts/Types/Shape.cs` shadows it.
- Without a Unity editor, verify with `Tools/compile-check/setup.sh` (once), then `Tools/compile-check/run.sh editor`.
  This checks C# compilation only; say so when you report results.
- `Tools/` is outside `Assets/`, so Unity ignores it.
