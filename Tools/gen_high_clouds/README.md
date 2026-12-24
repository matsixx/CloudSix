# High cloud maps

`HighCloudStreaks.png` (R hooked streaks, G long bands) and `HighCloudRipples.png`: cloud thickness only, read off
photographs, flattened to the view from below and stitched into repeating maps. CloudSix does all the light and colour.

`MidCloudMap.png` is the altocumulus: where each puff sits and how deep it is, from photo 7. The shader builds the 3D
clouds from it.

Photographs, all by John Robert McPherson (CC0, Wikimedia Commons), saved as `<work>/raw/<n>.jpg`:

| n | file |
|---|---|
| 1 | Cirrus 74 Sunbury Street Geebung L1020753 |
| 2 | Cirrus 74 Sunbury Street Geebung L1020751 |
| 3 | Cirrus 74 Sunbury Street Geebung L1030400 |
| 4 | Cirrus 74 Sunbury Street Geebung L1030360 (3840 px) |
| 5 | Cirrus 74 Sunbury Street Geebung L1030399 |
| 6 | Cirrocumulus Brook St Bowen Hills P1000421 (3840 px) |
| 7 | Cirrocumulus maculatus Powerhouse Theatre New Farm P1020632 (3840 px) |
| 9 | Cirrus undulatus 747 Sunbury Street Geebung L1030161 (3840 px) |

Python 3 with numpy and Pillow; `<work>/work` must exist.

```
python shape.py <work> <n>                       (each photo)
python quilt.py <work> q_hooks 21 '{"photos":[{"n":"1","turn":0,"w":1},{"n":"2","turn":0,"w":1.4},{"n":"5","turn":-78,"w":1.1},{"n":"4","turn":-26,"w":0.9}],"mean":0.19,"patch":8600,"step":0.62,"reuse":0.035,"rots":[-7,7],"full":0.9995}'
python quilt.py <work> q_bands 22 '{"photos":[{"n":"4","turn":-26,"w":1.6},{"n":"3","turn":-10,"w":1.2},{"n":"1","turn":0,"w":0.5},{"n":"2","turn":0,"w":0.5}],"mean":0.27,"patch":8600,"step":0.62,"reuse":0.03,"rots":[-7,7],"full":0.9995}'
python quilt.py <work> q_cells 13 '{"km":32,"coarse":31.25,"photos":[{"n":"6","turn":0},{"n":"7","turn":0,"w":1.3},{"n":"9","turn":35,"w":1.0}],"mean":0.36,"swing":0.06,"patch":5500,"step":0.6,"feather":60,"wide":330,"wobble":0.7,"reuse":0.025,"rots":[-7,7],"full":0.97}'
python maps.py <work> "<Unity project>/Assets/Volumetric clouds"

python even.py <work>
python quilt.py <work> q_alto 33 '{"km":24,"n":3072,"coarse":31.25,"photos":[{"n":"7e","turn":0,"w":1}],"mean":0.55,"swing":0.02,"patch":2700,"step":0.62,"feather":45,"wide":160,"wobble":0.6,"reuse":0.03,"rots":[-22,0,22,158,180,202],"full":0.985}'
python altocumulus_map.py <work> "<Unity project>/Assets/Volumetric clouds"
```
