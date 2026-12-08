# Startup artwork

A native Memoria package can put a PNG at `shell/square-logo.png` to replace the Square splash before the credits. The image is centered and fitted to the existing 640 × 400 panel, preserving its proportions and transparency. The startup timings, transitions and manual skip controls apply to the replacement.

On Remastered, a Demaster package can supply `layout_pc/logo/square-enix-logo.png` for the same splash. Memoria checks the original archived PNG first. If the package file matches that original, the usual startup artwork remains active. Other shell assets have separate resource contracts.

A regular native Memoria texture replacement targeting `main/square.lzs` takes precedence when it is present. Then Memoria tries the native shell path, followed by the Demaster path.

## Additional startup images

Put a PNG in `shell/slides/` and list it in `shell/startup-slides.json`. Slides play in document order between the publisher movie and the Square logo, once per startup. Confirm skips the current slide. Cancel opens the title menu immediately. Repeating the credits starts at the Square logo.

```json
{
  "schemaVersion": 1,
  "slides": [
    {
      "image": "shell/slides/opening.png",
      "fadeInMilliseconds": 500,
      "holdMilliseconds": 4500,
      "fadeOutMilliseconds": 500
    }
  ]
}
```

Each of the three durations accepts 0 through 60,000 milliseconds. Three zeroes omit the slide. Each document can contain up to 16 slides. An optional `imageSha256` pins the source bytes. The engine resolves each path within the same active package and fits the image into the 640 × 400 picture panel. A compatibility package can mount this document with `native-startup-slides-v1` and reference an image from its selected parent resources.
