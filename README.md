# ErsatzTV

ErsatzTV lets you transform your media library into a personalized, live TV experience - complete with EPG, channel scheduling, and seamless streaming to all your devices. Rediscover your content, your way.

[![contact](https://img.shields.io/badge/contact_us-510b80?style=for-the-badge)](https://hmcast.tv/contact)
[![features](https://img.shields.io/badge/vote_on_features-darkgreen?style=for-the-badge)](https://features.hmcast.tv/)
[![community](https://img.shields.io/badge/join_the_community-blue?style=for-the-badge)](https://discuss.hmcast.tv)

![epg-example](https://hmcast.tv/images/home/epg-example.png)

## How It Works

1. **Install ErsatzTV**: Download and set up the server on your system.
2. **Add Your Media**: Connect your media libraries and collections.
3. **Create Channels**: Design and schedule your own live channels.
4. **Stream Anywhere**: Watch on any device with IPTV and EPG support.

## Key Features

- **Custom channels**: Create and schedule your own live TV channels.
- **IPTV & EPG**: Stream with IPTV and Electronic Program Guide support.
- **Hardware Transcoding**: High-performance streaming with hardware acceleration (NVENC, QSV, VAAPI, AMF, VideoToolbox)
- **Media Server Integration**: Connect Plex, Jellyfin, Emby and more.
- **Music & Subtitles**: Mix music videos and enjoy subtitle support.
- **Open Source**: Free, open, and community-driven project.

## Documentation

Documentation is available at [hmcast.tv](https://hmcast.tv/docs/).

## Development Setup

### Streaming Engine Binary (BYOE — Bring Your Own Engine)

HMCast defines an open streaming engine contract (compatible with `ersatztv-channel` / ErsatzTV Next). Instead of bundling or downloading a fixed binary, you can provide any compatible engine binary and configure its path in **Settings > FFmpeg** (`ChannelEnginePath`), via the `ETV_NEXT_FOLDER` environment variable, or by placing the binary in the application directory.

See [docs/engine-contract.md](docs/engine-contract.md) for the full JSON contract specification (`channel_config`, `playout`, and `--version` convention).

## License

This project is inspired by [pseudotv-plex](https://github.com/DEFENDORe/pseudotv) and
is released under the [zlib license](LICENSE).
