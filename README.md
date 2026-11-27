# Hexpeak
**[▶ Play in browser](https://saturaspace.com/play/hexpeak/)**

Climb from Zermatt to the summit of the Matterhorn on a hex map built from real elevation and OpenStreetMap data. Every step costs stamina by its real height gain.

![Hexpeak gameplay: the last steps to the summit](media/gameplay.gif)

| | |
|---|---|
| ![Looking up at the Matterhorn from the hamlet of Schwarzsee](media/hero.jpg) | ![The whole model: Zermatt valley, Matterhorn and Monte Rosa](media/massif.jpg) |

## How to play

**Goal:** reach the Matterhorn summit, 4,478 m. You start in Zermatt at about 1,600 m.

- **Tap or click a hex next to the climber** to step onto it. The number on each neighbour is the stamina that step costs. A tap a little further away steps in that direction.
- Keyboard: **W A S D Q E** step north, south-west, south, south-east, north-west, north-east.
- **Stamina** starts at 100. Flat ground costs 2, downhill 1, and uphill costs more the higher the step: about 8 for +100 m, about 17 for +200 m. Glacier hexes cost 3 more. A step of more than 300 m is a wall and cannot be climbed; lakes block too.
- **Villages and huts restore stamina** and are checkpoints. If stamina reaches 0 you are too tired and go back to the last one.
- The panel shows the goal, your altitude, your stamina and the next hut or resting place on the way.
- Drag to turn the camera, pinch or scroll to zoom. **B** lets a bot climb a checked route (Zermatt, Blatten, Schwarzsee, Hörnlihütte, summit). **R** starts again.

## How to open it

1. Unity **6000.5.4f1** (Universal Render Pipeline, Input System).
2. Open the project folder, then the scene `Assets/Scenes/Hexpeak.unity`.
3. Press Play. The massif builds from the flat heightmap, then the climb starts.

Everything in the scene is built at runtime from `Assets/Resources/Hexpeak/map.json` (the hex grid) by the scripts in `Assets/Hexpeak/Scripts`.

To rebuild the map data from scratch (Python 3 with numpy and Pillow):

```
python Data/alps/fetch_alps.py     # downloads the elevation tiles and the OpenStreetMap extracts
python Data/alps/process_alps.py   # writes Assets/Resources/Hexpeak/map.json and heightmap.png
```

## The data

- Area: Zermatt valley, Matterhorn and Monte Rosa. Longitude 7.60 to 7.92, latitude 45.90 to 46.075.
- Elevation: 20 terrain tiles at zoom 12 (about 27 m per pixel), stitched and averaged into **18,204 hexes of 200 m**. Heights are drawn at 1.4x.
- From OpenStreetMap: 34 towns, villages and hamlets, 30 mountain huts, 60 named peaks with their altitude, 122 glacier outlines (the ice in the game is the real glacier extent), forests, lakes and 10 named rivers and streams.
- Named summit hexes stand at their surveyed height, because the average of a 200 m hex cuts the top off a sharp peak.

## Made by SATURA FOUNDRY

This is a bonus game. This week a map built from real public data went everywhere ([Karpathy's post](https://x.com/karpathy/status/2125779541952246039)), and the most common reply was that it isn't a game. So an AI agent built this playable version in [Satura Space](https://github.com/saturadev/satura-space) ([saturaspace.com](https://saturaspace.com)) from free open data.

In general terms, this is how it was made:

- The agent downloaded public elevation tiles and OpenStreetMap extracts for the Zermatt valley and wrote a script that turns them into a hex grid: height, glacier, forest, lake and river for every hex, plus the villages, huts and peaks.
- It built the game in Unity: the hex columns, chalets and huts are generated at runtime from that grid, and the stamina rules come straight from the height difference between neighbouring hexes.
- It tested by driving the running game: stepping, running out of stamina, reaching huts and the summit, and reading the game's state after each action. The same script that makes the map also searches a route from Zermatt to the summit that fits the stamina rules, and a bot climbed it in the game.
- It filmed the game with cameras placed in the scene and checked the frames.

More games: [saturaspace.com/games](https://saturaspace.com/games)

## Model and cost

- Model: **Claude Fable 5.2** in Claude Code.
- Active time: **113 minutes**.
- Estimated cost: **$40.96** at Anthropic API list prices.
- Tokens: 224 input, 372,403 output, 37,016,736 cache read, 1,166,421 cache write.

These numbers cover the whole project, including an earlier prototype on a different map that is not in this repo. The cost is an estimate at API prices.

## Credits and data attribution

- **Elevation:** Terrain Tiles on AWS Open Data (Mapzen/Tilezen).
- **Villages, huts, peaks, glaciers, forests, lakes, rivers:** © OpenStreetMap contributors, available under the [ODbL](https://opendatacommons.org/licenses/odbl/).
- The processed data files in this repo (`Assets/Resources/Hexpeak/map.json` and `heightmap.png`) are a derived database and are available under the ODbL.
- Font: Liberation Sans, from Unity's TextMesh Pro essential resources (SIL Open Font License).
- The game's code and art are under the MIT licence (see `LICENSE`).
