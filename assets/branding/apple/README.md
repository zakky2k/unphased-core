# Apple night chart

NightChart.png is the full-bleed source artwork derived from the approved Unphased night chart. It depicts the Moon, a yellow altitude curve and a teal terrain horizon. The artwork is illustrative and must not be used as a scientific reference.

AppIcon.png is the opaque 1024 × 1024 RGB export for Apple icon compilers. Use the same bytes in the iPhone and iPad app icon set and as the input for the macOS icon set. Leave final corner masking to the platform. Consumer repositories keep a versioned copy so standalone builds work offline.

To regenerate and inspect the export from this directory on macOS, run

```sh
sips -z 1024 1024 NightChart.png --out AppIcon.png
sips -g pixelWidth -g pixelHeight -g hasAlpha AppIcon.png
shasum -a 256 NightChart.png AppIcon.png
```

The same square artwork can be previewed under the watchOS circular mask. A tvOS icon requires separate landscape layers. Neither format changes the desktop or mobile source.
