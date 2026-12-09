# Changelog

## 1.0.1

- **Fixed:** error spam in the log (`OverflowException` in `MattNetwork.HandleMattState`) whenever someone pooped while PoopMod was installed. MattMod was sending on Photon event codes 171-176, which PoopMod already uses for 171-174. MattMod now uses codes 191-196 and ignores any payload that is not its own.
- **Fixed:** a possible null reference in the pinball friendly-fire check when a remote player's avatar has no `playerTransform`.
- Added the source link to the manifest and README.

**Everyone in a lobby must update to 1.0.1**, since the network event codes changed.

## 1.0.0

- Initial release.
