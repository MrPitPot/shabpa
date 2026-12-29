#!/usr/bin/env python3
"""Build the data-only Shabpa theme components from approved local source assets."""
import hashlib, json, re, zipfile, sys
from pathlib import Path
root=Path(__file__).resolve().parents[2]
assets=root/'src/Shabpa/Assets'
source=(root/'src/Shabpa/Core/PremiumThemes.cs').read_text()
credits=(assets/'winter-art-credits.txt').read_text()
sources={
'battlefield':'https://pixabay.com/videos/rain-city-abandoned-street-car-147176/',
'christmas':'https://pixabay.com/videos/christmas-christmas-tree-fireplace-191902/',
'embers':'https://www.pexels.com/video/burning-firewood-to-ashes-5197737/',
'fireflies':'https://pixabay.com/videos/tropical-forest-jungle-house-251615/',
'galaxy':'https://www.pexels.com/video/the-milky-is-seen-in-the-sky-above-a-lake-9341049/',
'inkwash':'https://www.pexels.com/video/slow-motion-footage-of-liquid-paint-4508069/',
'meteors':'https://www.pexels.com/video/time-lapse-of-shooting-stars-on-a-clear-night-sky-11773144/',
'mistmorn':'https://www.pexels.com/video/fog-over-lake-14067717/',
'orbit':'https://www.pexels.com/video/video-of-satellite-in-orbit-854277/',
'prism':'https://www.pexels.com/video/colorful-abstract-light-animation-loop-35405764/',
'sakura':'https://www.pexels.com/video/tree-branches-with-pink-flowers-swaying-in-the-wind-11959763/',
'snowfall':'https://www.pexels.com/video/a-snowy-night-6470375/',
'storm':'https://www.pexels.com/video/downpour-in-forest-13446069/',
'teahouse':'https://www.pexels.com/video/smoke-the-cabin-chimney-5950037/',
'tropicalstorm':'https://www.pexels.com/video/swaying-trees-and-plants-due-to-strong-rain-and-wind-6108100/'}
out=Path(sys.argv[1]);out.mkdir(parents=True,exist_ok=True)
sha=lambda b:hashlib.sha256(b).hexdigest()
manifest=[]
for key,url in sorted(sources.items()):
 m=re.search(r'New\("'+key+r'",\s*"([^"]+)",\s*"([^"]+)",\s*"([^"]+)",\s*"([^"]+)",\s*(\d+),\s*Scene\.(\w+),\s*(true|false),\s*"""(.*?)"""',source,re.S)
 assert m and url in credits
 fa,en,nfa,nen,price,scene,light,colors=m.groups()
 media=(assets/f'{key}-cinematic-v1.mp4').read_bytes()
 poster=(assets/f'{key}-cinematic-v1.jpg').read_bytes()
 d={'format':'shabpa-theme-component','version':1,'key':key,'scene':scene,'nameFa':fa,'nameEn':en,
    'descriptionFa':nfa,'descriptionEn':nen,'palette':dict(p.split('=') for p in colors.split()),'light':light=='true',
    'motionBytes':len(media),'motionSha256':sha(media),'posterBytes':len(poster),'posterSha256':sha(poster),
    'credit':url,'license':'CC0' if key=='orbit' else ('Pixabay Content License' if 'pixabay.com/' in url else 'Pexels License')}
 temp=out/(key+'.tmp')
 with zipfile.ZipFile(temp,'w',allowZip64=False) as z:
  for name,data in [('theme.json',json.dumps(d,ensure_ascii=False,sort_keys=True,separators=(',',':')).encode()),('motion.mp4',media),('poster.jpg',poster)]:
   info=zipfile.ZipInfo(name,(2026,12,29,0,0,0))
   info.compress_type=zipfile.ZIP_STORED
   z.writestr(info,data)
 b=temp.read_bytes();h=sha(b); name=f'{key}-{h[:16]}.shabtheme';temp.replace(out/name)
 manifest.append(dict(key=key,name=name,bytes=len(b),sha256=h,mediaBytes=len(media),mediaSha256=sha(media),posterBytes=len(poster),posterSha256=sha(poster)))
(out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
for x in manifest: print(f'        new("{x["key"]}", "{x["name"]}", {x["bytes"]}, "{x["sha256"]}", {x["mediaBytes"]}, "{x["mediaSha256"]}", {x["posterBytes"]}, "{x["posterSha256"]}"),')
