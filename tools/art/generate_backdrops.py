"""Original Ning landscape set. Offline, deterministic; Python 3 + Pillow.
Run from anywhere: python tools/art/generate_backdrops.py
Output: src/Assets/Backdrops/*.jpg (1920x1080). No downloaded imagery or fonts.
"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter
import math, random

ROOT = Path(__file__).resolve().parents[2]
DEST = ROOT / 'src/Assets/Backdrops'
S = 1.2
W, H = 1920, 1080

def rgb(c):
    if isinstance(c, tuple): return c
    c = c.lstrip('#'); return tuple(int(c[i:i+2],16) for i in (0,2,4))
def blend(a,b,t): return tuple(round(x+(y-x)*t) for x,y in zip(rgb(a),rgb(b)))
def xy(p): return tuple(v*S for v in p)
def poly(points, fill, outline=None, width=1):
    draw.polygon([xy(p) for p in points], fill=fill)
    if outline: line(points+[points[0]],outline,width)
def line(points, fill, width=1): draw.line([xy(p) for p in points], fill=fill, width=max(1,round(width*S)), joint='curve')
def ellipse(box, fill, outline=None, width=1): draw.ellipse(xy(box),fill=fill,outline=outline,width=max(1,round(width*S)))
def bezier(points, n=50):
    a,b,c,d=points
    return [((1-t)**3*a[0]+3*(1-t)**2*t*b[0]+3*(1-t)*t*t*c[0]+t**3*d[0],
             (1-t)**3*a[1]+3*(1-t)**2*t*b[1]+3*(1-t)*t*t*c[1]+t**3*d[1]) for t in (i/n for i in range(n+1))]
def curve(points,color,width=1): line(bezier(points),color,width)
def glow(x,y,r,color,alpha=100):
    global im, draw
    layer=Image.new('RGBA',(W,H)); ld=ImageDraw.Draw(layer)
    ld.ellipse(xy((x-r,y-r,x+r,y+r)),fill=(*rgb(color),alpha))
    layer=layer.filter(ImageFilter.GaussianBlur(r*S*.55))
    im=Image.alpha_composite(im.convert('RGBA'),layer).convert('RGB'); draw=ImageDraw.Draw(im)
def sky(top, horizon, bottom):
    global im,draw
    im=Image.new('RGB',(W,H)); draw=ImageDraw.Draw(im)
    for y in range(H):
        t=y/H
        c=blend(top,horizon,t/.68) if t<.68 else blend(horizon,bottom,(t-.68)/.32)
        draw.line((0,y,W,y),fill=c)
def ridge(y,amp,color,seed,sharp=False):
    r=random.Random(seed); pts=[(-60,y)]
    for x in range(-60,1681,60 if sharp else 22):
        yy=y-amp*(.48+.25*math.sin(x/210+seed)+.16*math.cos(x/87+seed*.8)+r.random()*(.32 if sharp else .035))
        pts.append((x,yy))
    poly(pts+[(1660,940),(-60,940)],color)
    return pts

def pine(x,y,h,color,snow=None):
    line([(x,y),(x,y-h)],color,h*.026)
    for j in range(6):
        t=j/6; yy=y-h+h*t*.76; half=h*(.1+t*.18)
        poly([(x,yy),(x-half,yy+h*.3),(x,yy+h*.25),(x+half,yy+h*.3)],color)
        if snow:
            poly([(x,yy),(x-half*.67,yy+h*.2),(x,yy+h*.15),(x+half*.7,yy+h*.21)],snow)

def stars(seed=12,n=90,color='#D0E0EF',bottom=460):
    r=random.Random(seed)
    for _ in range(n):
        x,y=r.uniform(60,1540),r.uniform(40,bottom); rad=r.choice([.6,.8,1,1.3,1.7])
        ellipse((x-rad,y-rad,x+rad,y+rad),color)

def lake(y,color,highlight,seed=10):
    poly([(0,y),(1600,y),(1600,900),(0,900)],color)
    r=random.Random(seed)
    for _ in range(80):
        yy=r.uniform(y+4,880); x=r.uniform(0,1600); length=r.uniform(9,110)*(yy-y+40)/300
        line([(x,yy),(x+length,yy)],blend(color,highlight,r.uniform(.08,.27)),r.choice([.7,1,1.2]))

def birds(x,y,color,n=5):
    for i in range(n):
        xx=x+i*28; yy=y+math.sin(i*1.3)*15
        curve([(xx-7,yy-2),(xx-2,yy-6),(xx,yy),(xx,yy+1)],color,1)
        curve([(xx,yy+1),(xx+4,yy-5),(xx+5,yy-5),(xx+10,yy-3)],color,1)

def river(color,edge=None):
    left=bezier([(970,530),(720,610),(1140,660),(660,900)])
    right=bezier([(984,530),(840,610),(1330,660),(1200,900)])
    poly(left+list(reversed(right)),color)
    if edge: line(left,edge,2); line(right,edge,2)

def crescent(x,y,r,color,cut):
    ellipse((x-r,y-r,x+r,y+r),color)
    ellipse((x-r*.45,y-r*1.15,x+r*1.2,y+r*.5),cut)

def tree_branch(points,width,color):
    pts=bezier(points)
    for i in range(len(pts)-1): line(pts[i:i+2],color,width*(1-.83*i/len(pts)))


def sakura():
    sky('#243654','#A887A9','#EAC3C4'); glow(1030,245,140,'#FFDCCC',145)
    ellipse((974,187,1104,317),'#FFE2D0')
    ridge(523,170,'#8E7C9C',2,True); ridge(590,130,'#686D8B',7); ridge(648,90,'#465A76',4)
    lake(638,'#3D596F','#F4BDD0')
    # Sunlight reflected on the still lake, gradually broken by ripples.
    r=random.Random(33)
    for i in range(50):
        y=647+i*4; x=1045+math.sin(i*.4)*15; half=15+i*.95
        line([(x-half,y),(x+half,y)],blend('#3D596F','#D6A9B9',.55*(1-i/70)),1.6)
    ridge(835,70,'#293E50',9); ridge(943,160,'#152B3D',12)
    # Far shrine on the shore.
    line([(1125,649),(1129,568)],'#3B3447',10); line([(1202,649),(1198,568)],'#3B3447',10)
    line([(1112,588),(1212,588)],'#C17C85',7)
    curve([(1101,560),(1130,569),(1195,569),(1222,559)],'#D89B9E',9)
    line([(1158,570),(1158,588)],'#584153',5)
    # Foreground sakura: curved trunk and fine branching, arranged away from left-hand titles.
    tree_branch([(1615,920),(1430,720),(1490,390),(1310,220)],65,'#302B42')
    tree_branch([(1480,627),(1320,570),(1260,355),(1050,331)],30,'#302B42')
    tree_branch([(1405,426),(1350,260),(1120,220),(940,160)],25,'#302B42')
    tree_branch([(1440,503),(1500,330),(1535,271),(1620,239)],26,'#302B42')
    tree_branch([(1332,311),(1400,210),(1410,150),(1360,73)],15,'#403348')
    tree_branch([(1182,252),(1160,174),(1060,116),(1038,86)],13,'#403348')
    tree_branch([(1285,481),(1220,451),(1160,400),(1120,411)],13,'#403348')
    clusters=[(1030,120,125),(1155,210,145),(1320,255,170),(1430,155,150),(1530,330,160),(1140,350,120),(1265,420,120),(1590,185,160)]
    r=random.Random(717)
    for cx,cy,rad in clusters:
        for _ in range(90):
            a=r.random()*math.tau; rr=rad*math.sqrt(r.random()); x=cx+math.cos(a)*rr; y=cy+math.sin(a)*rr*.47
            size=r.uniform(4,17); color=r.choice(['#D187A7','#E8A6BC','#F4BECA','#FACFCE','#BA789C'])
            ellipse((x-size,y-size*.66,x+size,y+size*.66),color)
        for _ in range(16):
            x=cx+r.uniform(-rad,rad); y=cy+r.uniform(-rad*.5,rad*.5)
            ellipse((x-2,y-2,x+2,y+2),'#FFE3D9')
    for _ in range(24):
        x=r.uniform(500,1450); y=r.uniform(350,800)
        poly([(x,y),(x+6,y-2),(x+9,y+2),(x+3,y+5)],'#E6A2B6')
    birds(580,310,'#525573',4)

def forest():
    sky('#081F2D','#548D87','#183D42'); glow(1040,360,200,'#A9CEAD',65)
    ellipse((990,238,1080,328),'#D5E6CD')
    ridge(560,230,'#416F77',21,True); ridge(630,150,'#2C5D65',8)
    for i in range(32): pine(i*60,655,70+(i%5)*15,'#28525A')
    lake(640,'#234950','#B6CEB1')
    ridge(785,60,'#193B43',5); ridge(960,170,'#0E2A34',12)
    for x,y,h in [(40,840,470),(1530,900,570),(1400,860,340),(155,840,290),(1310,890,245)]: pine(x,y,h,'#0A2530')
    r=random.Random(31)
    for _ in range(28):
        x=r.uniform(200,1400); y=r.uniform(600,880)
        ellipse((x-1.6,y-1.6,x+1.6,y+1.6),r.choice(['#CDDCA2','#6DA99A','#A9C88F']))
    birds(820,410,'#28525A',3)

def hills():
    sky('#5E8B9F','#EBD7A8','#87A296'); glow(1110,220,150,'#FFF0C9',95)
    ellipse((1040,160,1175,295),'#FBE6B5')
    ridge(540,145,'#A5BAB0',6); ridge(620,140,'#7A9B94',9); ridge(710,160,'#527F79',4)
    river('#D4CC9E','#A8C2AF'); ridge(960,255,'#315F5B',14)
    # Slender, irregular cypresses on the hillside.
    for x,y,h in [(1330,720,240),(1380,730,180),(1480,755,275),(310,705,130),(355,710,90)]:
        poly([(x-5,y),(x-22,y-h*.33),(x-17,y-h*.7),(x-3,y-h),(x+13,y-h*.7),(x+22,y-h*.28),(x+4,y)],'#2C5B59')
        line([(x,y),(x-1,y-h*.65)],'#244F50',2)
    r=random.Random(44)
    for _ in range(80):
        x=r.uniform(0,1600); y=r.uniform(795,900); size=r.uniform(1,2.4)
        ellipse((x-size,y-size,x+size,y+size),r.choice(['#A7B38A','#D2BE7F','#6C9581']))
    birds(750,330,'#607F84',5)

def midnight():
    sky('#101D3D','#4D6189','#152B4A'); stars(n=130,color='#B0C7E4')
    glow(1130,210,125,'#A4B8F4',58); crescent(1130,215,58,'#D6E4FC','#233353')
    ridge(560,220,'#435C83',32,True); ridge(628,150,'#304C74',14)
    lake(630,'#1D3858','#A2BFDB')
    ridge(840,80,'#142B49',6); ridge(960,180,'#10233D',12)
    for x,y,h in [(45,840,400),(1480,885,400),(1340,870,270)]: pine(x,y,h,'#0D213B')
    # Fine celestial arc, not a UI decoration.
    arc=[(1130+240*math.cos(t),215+240*math.sin(t)) for t in [math.pi*.16+i*.011 for i in range(205)]]
    line(arc,'#5B719A',.8)
    for a in [.5,1.4,2.5]:
        x,y=1130+240*math.cos(a),215+240*math.sin(a); ellipse((x-3,y-3,x+3,y+3),'#9EB4D2')

def frost():
    sky('#6D8DA9','#DDE5E6','#839CAE'); glow(1030,200,125,'#F9EFDC',75)
    ellipse((983,155,1083,255),'#F2EBDD')
    mountains=[(0,625),(120,380),(260,530),(470,250),(640,470),(810,350),(1050,565),(1240,270),(1530,550),(1600,450),(1600,900),(0,900)]
    poly(mountains,'#7E98AC')
    for x,y,size in [(120,380,100),(470,250,175),(810,350,125),(1240,270,180)]:
        poly([(x,y),(x-size*.62,y+size),(x-size*.1,y+size*.72),(x+size*.17,y+size*.92),(x+size*.35,y+size*.6),(x+size,y+size*1.2)],'#E0E7E5')
        poly([(x,y),(x+size*.12,y+size*.5),(x+size,y+size*1.2)],'#ACC0CD')
    ridge(665,90,'#688A9F',5)
    lake(650,'#83A6B6','#E3E4DD'); ridge(960,210,'#CCDADC',12)
    for x,y,h in [(100,838,350),(200,850,220),(1440,860,420),(1310,866,280),(1550,890,260)]: pine(x,y,h,'#416B7F','#C2D6DC')
    curve([(0,838),(300,775),(460,844),(680,837)],'#EDF0E8',4)

def amethyst():
    sky('#191B3D','#706294','#2A345E'); stars(seed=4,n=100,color='#C1B5DD')
    glow(1100,265,190,'#D8B1E4',90); ellipse((1045,207,1155,317),'#E3C5E7')
    ridge(680,125,'#534C79',6); ridge(810,150,'#3C3F68',12)
    for x,y,k in [(1070,560,1),(390,430,.55),(1450,390,.46),(750,690,.38)]:
        poly([(x-190*k,y),(x+150*k,y-18*k),(x+120*k,y+88*k),(x+5*k,y+235*k),(x-110*k,y+110*k)],'#2D3158')
        poly([(x-190*k,y),(x+5*k,y+235*k),(x-26*k,y+40*k)],'#47406E')
        poly([(x+150*k,y-18*k),(x+120*k,y+88*k),(x+5*k,y+235*k),(x+50*k,y+26*k)],'#222B4C')
        poly([(x-190*k,y),(x-80*k,y-32*k),(x+70*k,y-47*k),(x+150*k,y-18*k),(x+50*k,y+26*k),(x-26*k,y+40*k)],'#81739C')
        for dx,dy,h in [(-55,0,180),(20,-8,260),(78,0,128)]:
            xx=x+dx*k; yy=y+dy*k; hh=h*k; ww=hh*.17
            poly([(xx-ww,yy),(xx-ww,yy-hh*.7),(xx,yy-hh),(xx+ww,yy-hh*.75),(xx+ww,yy)],'#B29ACD')
            poly([(xx,yy-hh),(xx+ww,yy-hh*.75),(xx+ww,yy),(xx,yy+10*k)],'#766899')
            line([(xx-ww,yy-hh*.7),(xx,yy-hh),(xx,yy+10*k)],'#E0C6EC',1.3)
    ridge(1000,190,'#242D4D',8)

def nether():
    sky('#251E2C','#AA6054','#382D36'); glow(1090,440,230,'#FFB176',75)
    ridge(590,250,'#764D50',7,True); ridge(695,200,'#523A44',10,True)
    poly([(0,780),(300,640),(580,660),(870,550),(1200,610),(1600,540),(1600,900),(0,900)],'#392D3B')
    river('#EB8C62','#F4AE75')
    # Obsidian pillars flanking the molten valley.
    for x,y,h,w in [(100,890,460,175),(300,940,380,135),(1470,920,550,210),(1300,950,300,120)]:
        poly([(x-w/2,y),(x-w*.6,y-h*.8),(x-w*.2,y-h),(x+w*.43,y-h*.95),(x+w*.6,y)],'#282736')
        poly([(x-w*.2,y-h),(x+w*.43,y-h*.95),(x+w*.6,y),(x+w*.04,y)],'#44313E')
        line([(x-w*.2,y-h),(x+w*.04,y)],'#66505A',1)
    r=random.Random(15)
    for _ in range(42):
        x=r.uniform(370,1250); y=r.uniform(400,850); size=r.uniform(.8,2)
        ellipse((x-size,y-size,x+size,y+size),r.choice(['#E59B74','#C77861','#F7BD83']))
    for xx in [760,840,950]: curve([(xx,900),(xx+300,740),(xx-30,690),(960,576)],'#FFD09A',1.4)

def ocean():
    sky('#123C59','#276C7C','#102E48')
    # Underwater light shafts, softly merged into the water.
    global im, draw
    layer=Image.new('RGBA',(W,H)); ld=ImageDraw.Draw(layer)
    for x,w in [(760,85),(940,120),(1110,50),(1250,95)]: ld.polygon([xy(p) for p in [(x,-30),(x+w,-30),(x-270+w,700),(x-360,700)]],fill=(130,221,215,18))
    layer=layer.filter(ImageFilter.GaussianBlur(12)); im=Image.alpha_composite(im.convert('RGBA'),layer).convert('RGB'); draw=ImageDraw.Draw(im)
    ridge(720,180,'#22576A',3); ridge(835,200,'#18445C',7); ridge(980,190,'#102F49',4)
    # Jellyfish bells and thin, flowing tentacles.
    for x,y,k in [(1110,300,1),(1330,470,.6),(830,440,.38)]:
        pts=bezier([(x-85*k,y),(x-85*k,y-112*k),(x+85*k,y-112*k),(x+85*k,y)])
        pts+=bezier([(x+85*k,y),(x+30*k,y+24*k),(x-30*k,y+24*k),(x-85*k,y)])
        poly(pts,'#6DAAB4'); line(pts,'#ABD6D6',1.4)
        curve([(x-55*k,y),(x-20*k,y-10*k),(x+20*k,y-10*k),(x+55*k,y)],'#C2DDDB',1.5)
        for i in range(7):
            xx=x+(i-3)*20*k
            curve([(xx,y+8*k),(xx+50*k,y+65*k),(xx-50*k,y+140*k),(xx+10*k,y+208*k)],'#83BAC4',1.1)
    # Coral as branching lines, with no raster texture noise.
    def coral(x,y,h,angle,depth,color):
        xx=x+math.cos(angle)*h; yy=y+math.sin(angle)*h
        line([(x,y),(xx,yy)],color,max(1,depth*2))
        if depth:
            coral(xx,yy,h*.67,angle-.43,depth-1,color); coral(xx,yy,h*.58,angle+.6,depth-1,color)
    coral(150,920,120,-math.pi/2,4,'#427F87'); coral(1490,940,140,-math.pi/2,4,'#386D80')
    coral(1370,940,80,-math.pi/2,3,'#628B96')
    for x,y in [(680,350),(710,340),(739,350),(768,358),(1250,640),(1277,650)]:
        poly([(x-9,y),(x,y-4),(x+8,y),(x,y+4)],'#92C5CB'); poly([(x+6,y),(x+13,y-5),(x+13,y+5)],'#92C5CB')

def paper():
    sky('#DDDDCE','#F1E8CF','#C0C4AE')
    ellipse((1080,150,1210,280),'#CA9E7F')
    ridge(560,160,'#BBC1B3',3); ridge(650,150,'#99AEA4',8); ridge(760,160,'#6D938B',12)
    river('#DDD7BC','#ABB8A0'); ridge(980,220,'#426F69',10)
    for i in range(6):
        curve([(0,720+i*23),(240,670+i*26),(380,760+i*20),(640,715+i*27)],'#89A69A',1)
    birds(780,330,'#647E78',6)
    for x in [1330,1400,1450,1500,1530]:
        curve([(x,940),(x-15,800),(x+30,720),(x+10,640)],'#4A7167',2)
        for j in range(4):
            y=700+j*45; poly([(x,y),(x-35,y-30),(x-60,y-31),(x-35,y-6)],'#527B6E')
            poly([(x,y+15),(x+30,y-6),(x+50,y-10),(x+33,y+10)],'#527B6E')

def terminal():
    sky('#071D21','#174139','#071D21')
    # Quiet wireframe terrain; no fast digital rain in the high-contrast theme.
    for row in range(15):
        pts=[]
        for col in range(41):
            x=col*40; z=math.exp(-((x-1120)/250)**2)*180+math.exp(-((x-450)/200)**2)*65
            y=460+row*32-z*(1-row/22)+math.sin(x/155+row*.12)*14
            pts.append((x,y))
        line(pts,blend('#164B42','#6EA789',row/40),1)
    for col in range(41):
        x=col*40; pts=[]
        for row in range(15):
            z=math.exp(-((x-1120)/250)**2)*180+math.exp(-((x-450)/200)**2)*65
            pts.append((x,460+row*32-z*(1-row/22)+math.sin(x/155+row*.12)*14))
        line(pts,'#255B4E',.7)
    ellipse((1060,120,1175,235),None,'#8CB699',1.1)
    line([(1030,178),(1205,178)],'#5B8E76',.8)
    stars(seed=40,n=32,color='#75A38D',bottom=270)

SCENES={'dark':forest,'light':hills,'midnightblue':midnight,'amethyst':amethyst,'netherember':nether,'oceandepth':ocean,'frost':frost,'sakura':sakura,'paper':paper,'terminal':terminal}
if __name__ == '__main__':
    DEST.mkdir(parents=True,exist_ok=True)
    for name,scene in SCENES.items():
        scene()
        im.save(DEST/f'{name}.jpg',quality=94,subsampling=0,optimize=True)
        print(name, im.size)
