# Making skins

A skin is a folder with a file `style.qss` and some pictures. The format is that of Launchy 2.x, so its skins work as they are, and so do guides written for it.

Put the folder into `%AppData%\Relaunchy\skins` (Options, Skins, "Open skins folder"), choose the skin once, and reload it with Shift + F5 after each change. To share a skin, zip the folder.

The easiest start is a copy of `skins\Quicksilver` from the program's folder.

## Files

| File | Use |
|---|---|
| `style.qss` | Layout, fonts and colours |
| `frame.png` | The picture of the window, with transparency. Its size is the size of the window |
| `background.png`, `mask.png`, `alpha.png` | What older Launchy skins use instead of `frame.png` |
| `author.txt` | Shown in the options |
| `spinner.gif`, `spinner.mng` | Shown while the catalog is being scanned |

**Sharp on every screen.** Add `frame@2x.png` and `frame@3x.png`, drawn two and three times as large. Relaunchy takes the one that suits the screen; all sizes in `style.qss` stay those of `frame.png`. This works for every picture. Launchy itself ignores the extra files.

## Parts

| Name | Part |
|---|---|
| `#launchy` | The window. Needs a geometry only when there is no picture |
| `#input` | Where one types |
| `#output` | The name of the best match |
| `#outputIcon` | Its icon |
| `#alternatives` | The list. The height in its geometry is ignored: that depends on the number of rows |
| `#alternatives::item`, `#alternatives::item:selected` | Its rows |
| `#alternativesPath`, `#alternativesPath:selected` | The second line in a row |
| `#altScroll:vertical`, with `::handle`, `::add-line`, `::sub-line` | Its scroll bar |
| `#opsButton`, `#closeButton`, with `:hover` and `:pressed` | Buttons for the options and for exiting. Leave them out if the skin has none |
| `#workingAnimation` | The place of the spinner |

## Properties

- `qproperty-geometry: rect(left top width height);` the position in the window
- `qproperty-alignment: "AlignLeft | AlignVCenter";`
- `font`, `font-family`, `font-size`, `font-weight`, `font-style`
- `color`, `background`, `background-color`, `background-image`, `background-repeat`, `image`
- `alternate-background-color`, `selection-color`, `selection-background-color`
- `border`, its variants by side, `border-radius`, `border-image`
- `padding`, `margin`, `width`, `height`

Colours can be `#RGB`, `#RRGGBB`, `#AARRGGBB` (alpha comes first, as in Qt), `rgb()`, `rgba()`, `hsv()`, names, or a `qlineargradient()` or `qradialgradient()`. Sizes can be in `px` or `pt`.

Icons of one colour that would vanish on the background, such as a white one on white, are inverted. Relaunchy judges the background by the colours and the picture of the skin.
