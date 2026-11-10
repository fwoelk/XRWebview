# Mirror the Remote Browser with CDP screencast, not WebRTC

Frames reach the Panel as JPEG images from `Page.startScreencast` over the Chrome DevTools Protocol, decoded on the Quest CPU. WebRTC (`com.unity.webrtc`) would give hardware video decode and audio, but is a much larger dependency and a separate streaming stack; CDP gives us input, navigation and frames over one WebSocket. The cost is no audio and a JPEG decode budget on the headset, which the Overlay exists to measure. The `IBrowserBackend` seam keeps a WebRTC Backend possible later.
