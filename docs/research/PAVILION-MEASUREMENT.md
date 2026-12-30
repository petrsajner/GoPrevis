# Building a pavilion: plain MCP and the Python SDK

30 December 2026. An agent gets a written list of 27 kinds of parts with dimensions and three cameras and builds the set in an empty project of a running GoPrevis. Three runs with the MCP server of the released 0.33.1 and three with the `goprevis` SDK of 0.34.0. Every run is a new agent of the same model without any finished script; both runs of a pair went at the same time, each with its own editor, so that both had the same conditions. The MCP agents got a ready function for calling tools, the tool descriptions and the agent guide; the SDK agents got the SDK guide.

Seconds from the first command of the agent, reading of the guide included. "Checked" means that the agent looked at the three pictures from GoPrevis itself, corrected what was wrong and looked again.

| Run | First code | Three views | Checked | Fixes | Lines of the script |
|---|---:|---:|---:|---:|---:|
| MCP 1 | 161.8 | 167.4 | 195.8 | 3 | 165 |
| MCP 2 | 153.1 | 160.9 | 198.0 | 3 | 210 |
| MCP 3 | 168.9 | 172.4 | 190.7 | 0 | 220 |
| **MCP, median** | **161.8** | **167.4** | **195.8** | **3** | **210** |
| SDK 1 | 105.2 | 120.2 | 171.3 | 4 | 146 |
| SDK 2 | 103.4 | 118.4 | 186.7 | 4 | 162 |
| SDK 3 | 110.9 | 126.8 | 165.3 | 3 | 150 |
| **SDK, median** | **105.2** | **120.2** | **171.3** | **4** | **150** |

![Front, from above and from the divan](PAVILION-MEASUREMENT.jpg)

The pictures are brightened; the sets have the same scope and look alike.

**Mesh operations written by hand.** Every MCP script has its own functions for turned surfaces, boxes, normals and winding and writes GLB files itself, 12 to 17 functions in all, because `create_mesh` of 0.33.1 shades every face flat. Two SDK scripts have no mesh of their own, the third has one for the steps.

## The dome 35 cm higher after changes by hand

In every finished project the table was moved, a curtain painted blue and the front camera moved. Then the same agent raised the dome and the finial.

| | Three views | Saved |
|---|---|---|
| MCP | 27.2, 16.0, 17.9; median 17.9 s | 27.5, 26.0, 24.4; median 26.0 s |
| SDK | 19.1, 12.8, 11.3; median 12.8 s | 27.4, 21.2, 21.7; median 21.7 s |

The lower ring, all IDs and the changes by hand stayed in all six. In SDK run 1 the table had not really moved, because the test changed a value that an object in a group does not use; its color and camera were tested there. The MCP agents stretched the dome by its scale and did not touch their scripts, which would have overwritten the artist. The SDK agents changed the height in the script and ran it again; the script stays valid for the next change.

## What it showed

The SDK is faster to the checked result by 13 % and to the first code by 35 %. It lost time in fixes: a camera could not have the name of a part, `moved` did not take a tuple, pleats of a long oval crowded at its ends, a rounded profile was not possible and the guide did not list the arguments. All of that was corrected afterwards. One more run with the corrected SDK had its first code after 89.8 s, three views after 92.8 s without a fix before them, and was checked after 135.3 s with one fix. Its first pictures were 960 pixels wide instead of 1120, which was part of that fix. It is a single run and not part of the medians.

A pilot pair with an assignment that left the ornament open took 239 s with MCP and 242 s with the SDK. Both agents spent the time on additional ornament, so the list of parts was made exact and the pilot is not counted.

Three runs of each kind are few and the agent is only one model. The times cannot be compared with the 46.6 to 80.3 s of the earlier build of the same pavilion, whose author already knew the layout and the tool. Blender was not measured.
