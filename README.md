# Scope Editor for SPT 5.0.0 and 4.1.7

Scope Editor lets you customize the scopes and red dots on your weapons, right on the edit build screen. You can:

- **Swap the reticle** for one from any other scope, or use your own picture
- **Change its size and color** (including live in-raid reticle resizing via keybinds or the F12 slider)
- **Drag the scope along the rail** to where you want it

For example, you can put the Razor HD reticle on the Vudu and make it 50% bigger. It works with Tarkov's own scopes and with scopes added by other mods, and your changes also show in raids.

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
- 9 quick colors, red, green and blue sliders to mix any other, or keep the original color
- **Reticle glow:** turn off the glow around a reticle
- Your own reticles: PNG, JPG, WebP, animated GIF and War Thunder user sights (`.blk`)
- Drag the scope along the rail on the edit build screen
- Reticle growth on scopes like the Vudu can be turned off
- Changes are saved and stay after a restart

## Install

1. Download the zip for your SPT version from the [latest release](../../releases/latest):
   - SPT 5.0.0: `ScopeEditor-1.2.0.zip`
   - SPT 4.1.7: `ScopeEditor-1.2.0-SPT4.1.7.zip`
2. Unpack it into your SPT folder, the one with `EscapeFromTarkov.exe`. The mod ends up in `BepInEx\plugins\ScopeEditor`.
3. Start the game.

On SPT 4.1.7, do not use it together with Scope Reticle Rescaler. Both change the reticle size.

It works together with Tyfon's Weapon Customizer. If that is installed, moving scopes in Scope Editor is off and you move them with Weapon Customizer, by dragging the slot icon. Positions you set in Scope Editor before are kept, but not used.

On first start the mod creates these next to its DLL:

- `reticles` - put your own pictures (PNG, JPG, WebP, GIF) and War Thunder sights here
- `settings.json` - what you changed
- `cache` - reticles copied from the game's scopes on your PC. Safe to delete.

## Use

1. Open a weapon in the edit build or weapon modding screen.
2. Click **Scope editor** at the top right, or press **F7**.
3. Drag the scope along the rail, or use the window.

Example, Razor reticle on the Vudu at 150%: attach the Vudu, click **Choose reticle...**, search `razor`, pick the Razor HD, and set **Size** to 150%.

- Reticle, size, color and glow apply to **every copy** of that scope, also in raids.
- Position applies to that scope on that weapon and mount.
- If the scope is in a mount, the mount slides along with it, also when two mounts are stacked. Turn off **Move mount too** to move only the scope.
- F7 and the window size can be changed in the BepInEx config.
- **In-raid reticle resizing (F12 -> In-Raid Reticle Size):** resize the active sight's reticle live in raid (or the hideout shooting range) with **Decrease reticle size** (`Alt + -`), **Increase reticle size** (`Alt + =`), or the **Reticle size** slider in F12. Changes apply immediately and save to `settings.json`.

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

### The reticle gets bigger when I zoom in

That is normal on some scopes. Tarkov has two kinds of zoom scopes:

- **The reticle grows with the zoom:** Vudu, March, S&B PM II, ATACR and some others. It is small at low zoom and largest at full zoom. This also happens to any reticle you put on these scopes.
- **The reticle always stays the same size:** all others, such as the Razor HD.

The scope decides this, not the reticle. A Razor reticle on a Vudu grows, and a Vudu reticle on a Razor does not.

On scopes that grow, **Size** sets how big the reticle is at full zoom. If you don't want it to grow, turn off **Grows when you zoom in**. It then has that size at every zoom. The button is only there on scopes that grow.

### My scope has more than one magnification or reticle

Some scopes, like the PS-320, Specter DR and HS401G5, have several sights in one. A button in the editor shows which one you are looking at. For example, **6x - click for 1x** means you see the 6x sight, and a click takes you to the 1x sight.

By default, a change applies to all magnifications (or all reticles) of that scope at once. To give each its own reticle, size or color, turn off **Change all ... together**, then switch between them and edit each one.

### Does moving a scope change the weapon?

Only how it looks and how close the scope is to your eye when you aim. Further back looks bigger, further forward looks smaller. Ergonomics, recoil and accuracy stay the same.

### The inventory picture still shows the old position

Close the editor. The pictures are redrawn then, with the scope in its new place.

### Are my changes saved?

Yes, by themselves. They are still there after you restart the game or the server. To undo them, use the **Use original** buttons, or **Reset everything on this sight**.

### Can other players see it?

No. The mod only changes your own game, so others see the normal scope.

## Build

For SPT 5.0.0, in the `ScopeEditor` folder: `dotnet build -c Release` (.NET 10 SDK). If SPT is not in `C:\SPT`: `dotnet build -c Release -p:SptDir="D:\SPT"`.

For SPT 4.1.7, first run `dotnet run -c Release` in the `Publicize` folder. It makes a copy of the game code to compile against, which must not be shared. Then run `dotnet build -c Release` in `ScopeEditor.Spt4`. If SPT is not in `C:\SPT 4.1.7`, add `-p:SptDir="..."` to both.

The tests in `ScopeEditor.Tests` run without the game: `dotnet run -c Release`. They need Windows for WebP and GIF.
