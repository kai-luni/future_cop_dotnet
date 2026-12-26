## Problem

Recognising `ad21` in the movie demux does not prove that the ordinary audio unpacker splits its two channels. Narrowing the stereo check to `ad20` alone would duplicate the full `ad21` payload into both channels.

## Evidence

- PS1 `76bbd148`: `tests/host/leaf_formats_harness.c:262-269,290-300` (`@leaf 80086FE4`, `gMovieAudioChunkPush` / `func_80086FE4`) uses `ad2X` to exercise the masked prefix. `src/game/video-mdec-movies/gMovieStreamDemux.c:158-169` actually dispatches `ad20` and `ad21` to the ordinary producer, not the `au00`/`au01` path. `gMovieAudioChunkPush.c:51-68,82-90,107` skips 16 bytes, halves the payload and advances by one channel's length.
- Port `b0779b5a`: `src/FutureCop.Assets/WveDemux.cs:79-87` and `WveMoviePlayer.cs:212-223` deliver the complete chunk. `src/FutureCop.Audio/SoundMixer.cs:2238,1867-1870` calls `src/FutureCop.Audio/MovieAudioChunk.cs:35-45`, which masks off the last tag byte.
- `git grep -nE 'gMovieAudioChunkPush|"ad21"|0x61643231' -- tests` returns no matches. `tests/golden/wve-demux.vectors:10` does route `ad21`, but declares only eight bytes, not a decodable payload. `tests/FutureCop.Assets.Tests/MovieAudioTests.cs:73-85,118-130,327-342` uses `Ad10` for audio-only playback and `ad20` for stereo. A raw tag scan found no `ad21` in the 25 disc WVE files or `EA_LOGO.FSV`. This is a format regression, separate from boot audibility and device timing.

## Task

Add a synthetic audio-only `WveMoviePlayer.FromBytes(...).Play` case with an observing `IMovieAudioClock`. Capture the ordinary and split calls separately and use the real `MovieAudioChunk.Unpack` on the delivered bytes, not a test parser. Use a 48-byte `ad21` chunk with big-endian size, zero header extension and two zero-filled 16-byte ADPCM blocks except byte 0 = 12 in both and byte 2 = `0x71` left / `0x24` right.

## Acceptance

- Run `leaf_formats_test.sh`; replay the accepted `ad21` tag against the original producer with both cursors zero. Scratch QEMU observed write cursor 16 and channel byte 2 values `0x71` and `0x24` respectively. The harness-only `ad2X` must not become a new demux tag.
- Assert complete playback, one ordinary push, no split push and both exact 16-byte outputs in order. Retain `ad20` as a positive control. No video or live sound device is needed.
- Replace just the masked stereo predicate with exact `ad20` equality. The `ad21` payload assertions must fail even though routing still succeeds. Restore byte-identically and rebuild green.
