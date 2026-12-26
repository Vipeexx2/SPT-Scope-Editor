# Scope Editor for SPT 5.0.0

Change the reticle, its size and color, and where the scope sits on the rail. Works on magnified scopes and red dots, from the game or from mods.

<table>
  <tr>
    <th width="50%">Original</th>
    <th width="50%">Enlarged</th>
  </tr>
  <tr>
    <td><img src="images/red-dot-original.webp" alt="Red dot sight with its original reticle"></td>
    <td><img src="images/red-dot-enlarged.webp" alt="The same sight with a larger reticle"></td>
  </tr>
  <tr>
    <th colspan="2">TAC30 reticle in VUDU</th>
  </tr>
  <tr>
    <td colspan="2"><img src="images/magnified-scope.webp" alt="TAC30 reticle in the VUDU scope"></td>
  </tr>
  <tr>
    <th colspan="2">The editor on the build screen</th>
  </tr>
  <tr>
    <td colspan="2"><img src="images/scope-editor-window.webp" alt="Scope editor window next to an M4A1 with a moved VUDU scope"></td>
  </tr>
</table>

## Features

- Put the reticle of any scope on any other, for example the Razor HD reticle on the Vudu
- Size from 10% to 400%
- 9 colors to choose from: black, white, red, orange, yellow, green, light blue, blue and pink, or keep the original color
- Your own reticles: PNG, JPG, WebP, animated GIF and War Thunder user sights (`.blk`)
- Drag the scope along the rail on the edit build screen
- Reticle growth on scopes like the Vudu can be turned off
- Changes are saved and stay after a restart

## Install

1. Download `ScopeEditor-1.0.0.zip` from the [latest release](../../releases/latest).
2. Unpack it into your SPT folder, the one with `EscapeFromTarkov.exe`. The mod ends up in `BepInEx\plugins\ScopeEditor`.
3. Start the game.

On first start the mod creates these next to its DLL:

- `reticles` - put your own pictures (PNG, JPG, WebP, GIF) and War Thunder sights here
- `settings.json` - what you changed
- `cache` - reticles copied from the game's scopes on your PC. Safe to delete.

## Use

1. Open a weapon in the edit build or weapon modding screen.
2. Click **Scope editor** at the top right, or press **F7**.
3. Drag the scope along the rail, or use the window.

Example, Razor reticle on the Vudu at 150%: attach the Vudu, click **Choose reticle...**, search `razor`, pick the Razor HD, and set **Size** to 150%.

- Reticle, size and color apply to **every copy** of that scope, also in raids.
- Position applies to that scope on that weapon and mount.
- If the scope is in a mount, the mount slides along with it. Turn off **Move mount too** to move only the scope.
- F7 and the window size can be changed in the BepInEx config.

## War Thunder sights

Put the `.blk` file of a user sight in `reticles` and choose it under **My files**. If it came in a zip, unpack it first. The mod draws it and fits it to the scope; **Size** changes it further.

- Lines, circles, filled shapes, texts and the horizontal scale are drawn. The color is the one in the file.
- The distance scale for shells (`crosshair_distances`) is left out: it depends on the gun of the tank.
- Marks in thousandths do not match real distances in Tarkov.
- Packed (binary) `.blk` files cannot be read.

## Your own pictures

- Square, with the aiming point exactly in the middle. 1024 x 1024 is a good size, 2048 x 2048 the maximum.
- PNG, JPG, WebP and GIF work. Animated GIFs play in a loop. Of an animated WebP only the first frame is used.
- Moving pictures are shown with up to 512 x 512 pixels, less if they have many frames, and with at most 300 frames.
- There is a moving example in [`examples/pulse.gif`](examples/pulse.gif).
- WebP needs the "WebP Image Extensions" from the Microsoft Store, which most PCs already have.
- Best with a transparent background. Without one, the color of the corners is removed.
- Red dots add light, so black cannot be shown on them. Black reticles take the sight's own color there.

## Good to know

- On first focal plane scopes (Vudu, March, S&B PM II, ATACR and some others) the reticle grows when you zoom in, also one that you put on them. On all others, such as the Razor HD, it keeps its size. **Size** is the size at full zoom. Turn off **Grows when you zoom in** to keep that size at every zoom.
- Scopes with several magnifications or reticles (PS-320, Specter DR, HS401G5...) have a button that switches between them, for example **6x - click for 1x**. They are changed as one. Turn off **Change all ... together** to edit each of them.
- Moving a scope changes how it looks and how far it is from your eye when aiming. It does not change weapon stats.
- Inventory pictures show the moved scope. They are redrawn when you close the editor.
- Only you see the changes.

## Build

In the `ScopeEditor` folder: `dotnet build -c Release` (.NET 10 SDK). If SPT is not in `C:\SPT`: `dotnet build -c Release -p:SptDir="D:\SPT"`.
The tests in `ScopeEditor.Tests` run without the game: `dotnet run -c Release`. They need Windows for WebP and GIF.
