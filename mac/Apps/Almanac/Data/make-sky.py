"""Makes sky.txt.gz from figures.txt and Wikidata (CC0).
   python3 -I make-sky.py <an empty folder for the four downloads> sky.txt.gz
Uses the files in the folder when they are there; otherwise asks query.wikidata.org once for each."""
import csv,sys,gzip,math,os,time,collections,urllib.parse,urllib.request,statistics as S
D=sys.argv[1].rstrip('/')+'/'
Q={'a': 'SELECT DISTINCT ?hip ?v ?ra ?dec WHERE { ?s p:P1215 ?ms . ?ms ps:P1215 ?v ; pq:P1227 wd:Q4892529 . FILTER(?v < 5.6) ?s p:P528 ?c . ?c ps:P528 ?hip ; pq:P972 wd:Q537199 . ?s wdt:P6257 ?ra ; wdt:P6258 ?dec . }',
   'b': 'SELECT DISTINCT ?hip ?b WHERE { ?s p:P1215 ?ms . ?ms ps:P1215 ?v ; pq:P1227 wd:Q4892529 . FILTER(?v < 5.6) ?s p:P528 ?c . ?c ps:P528 ?hip ; pq:P972 wd:Q537199 . ?s p:P1215 ?bs . ?bs ps:P1215 ?b ; pq:P1227 wd:Q6746395 . }',
   'p': 'SELECT DISTINCT ?hip ?p WHERE { ?s p:P1215 ?ms . ?ms ps:P1215 ?v ; pq:P1227 wd:Q4892529 . FILTER(?v < 5.6) ?s p:P528 ?c . ?c ps:P528 ?hip ; pq:P972 wd:Q537199 . ?s wdt:P2214 ?p . }',
   'n': "SELECT DISTINCT ?hip ?con ?name WHERE { ?s p:P1215 ?ms . ?ms ps:P1215 ?v ; pq:P1227 wd:Q4892529 . FILTER(?v < 5.6) ?s p:P528 ?c . ?c ps:P528 ?hip ; pq:P972 wd:Q537199 . ?s wdt:P59 ?k . ?k rdfs:label ?con . FILTER(LANG(?con)='en') ?s rdfs:label ?name . FILTER(LANG(?name)='en') }"}
for k,v in Q.items():
    if os.path.exists(D+k+'.csv'): continue
    r=urllib.request.Request('https://query.wikidata.org/sparql',urllib.parse.urlencode({'query':v}).encode(),{'User-Agent':'ArctoliteAlmanac/1.2 (one-off data query)','Accept':'text/csv'})
    open(D+k+'.csv','wb').write(urllib.request.urlopen(r).read()); time.sleep(4)

def rd(f):
    d=collections.defaultdict(list)
    for r in list(csv.reader(open(D+f,encoding='utf8')))[1:]: d[r[0]].append(r[1:])
    return d
a,b,p,n=[rd(x+'.csv') for x in 'abpn']
st={}
for h,r in a.items():
    v=min(float(x[0]) for x in r); ra=float(r[0][1]); de=float(r[0][2])
    bb=[float(x[0]) for x in b.get(h,[])]; pp=[float(x[0]) for x in p.get(h,[])]
    nm=n.get(h,[['','']])[0]
    st[h]=dict(h=h,v=v,ra=ra,dec=de,bv=(S.median(bb)-v if bb else None),p=(max(pp) if pp else None),con=nm[0],name=nm[1])
G={'And':'Andromedae','Ant':'Antliae','Aps':'Apodis','Aqr':'Aquarii','Aql':'Aquilae','Ara':'Arae','Ari':'Arietis','Aur':'Aurigae','Boo':'Boötis','Cae':'Caeli','Cam':'Camelopardalis','Cnc':'Cancri','CVn':'Canum Venaticorum','CMa':'Canis Majoris','CMi':'Canis Minoris','Cap':'Capricorni','Car':'Carinae','Cas':'Cassiopeiae','Cen':'Centauri','Cep':'Cephei','Cet':'Ceti','Cha':'Chamaeleontis','Cir':'Circini','Col':'Columbae','Com':'Comae Berenices','CrA':'Coronae Australis','CrB':'Coronae Borealis','Crv':'Corvi','Crt':'Crateris','Cru':'Crucis','Cyg':'Cygni','Del':'Delphini','Dor':'Doradus','Dra':'Draconis','Equ':'Equulei','Eri':'Eridani','For':'Fornacis','Gem':'Geminorum','Gru':'Gruis','Her':'Herculis','Hor':'Horologii','Hya':'Hydrae','Hyi':'Hydri','Ind':'Indi','Lac':'Lacertae','Leo':'Leonis','LMi':'Leonis Minoris','Lep':'Leporis','Lib':'Librae','Lup':'Lupi','Lyn':'Lyncis','Lyr':'Lyrae','Men':'Mensae','Mic':'Microscopii','Mon':'Monocerotis','Mus':'Muscae','Nor':'Normae','Oct':'Octantis','Oph':'Ophiuchi','Ori':'Orionis','Pav':'Pavonis','Peg':'Pegasi','Per':'Persei','Phe':'Phoenicis','Pic':'Pictoris','Psc':'Piscium','PsA':'Piscis Austrini','Pup':'Puppis','Pyx':'Pyxidis','Ret':'Reticuli','Sge':'Sagittae','Sgr':'Sagittarii','Sco':'Scorpii','Scl':'Sculptoris','Sct':'Scuti','Ser':'Serpentis','Sex':'Sextantis','Tau':'Tauri','Tel':'Telescopii','Tri':'Trianguli','TrA':'Trianguli Australis','Tuc':'Tucanae','UMa':'Ursae Majoris','UMi':'Ursae Minoris','Vel':'Velorum','Vir':'Virginis','Vol':'Volantis','Vul':'Vulpeculae'}
N={'And':'Andromeda','Ant':'Antlia','Aps':'Apus','Aqr':'Aquarius','Aql':'Aquila','Ara':'Ara','Ari':'Aries','Aur':'Auriga','Boo':'Boötes','Cae':'Caelum','Cam':'Camelopardalis','Cnc':'Cancer','CVn':'Canes Venatici','CMa':'Canis Major','CMi':'Canis Minor','Cap':'Capricornus','Car':'Carina','Cas':'Cassiopeia','Cen':'Centaurus','Cep':'Cepheus','Cet':'Cetus','Cha':'Chamaeleon','Cir':'Circinus','Col':'Columba','Com':'Coma Berenices','CrA':'Corona Australis','CrB':'Corona Borealis','Crv':'Corvus','Crt':'Crater','Cru':'Crux','Cyg':'Cygnus','Del':'Delphinus','Dor':'Dorado','Dra':'Draco','Equ':'Equuleus','Eri':'Eridanus','For':'Fornax','Gem':'Gemini','Gru':'Grus','Her':'Hercules','Hor':'Horologium','Hya':'Hydra','Hyi':'Hydrus','Ind':'Indus','Lac':'Lacerta','Leo':'Leo','LMi':'Leo Minor','Lep':'Lepus','Lib':'Libra','Lup':'Lupus','Lyn':'Lynx','Lyr':'Lyra','Men':'Mensa','Mic':'Microscopium','Mon':'Monoceros','Mus':'Musca','Nor':'Norma','Oct':'Octans','Oph':'Ophiuchus','Ori':'Orion','Pav':'Pavo','Peg':'Pegasus','Per':'Perseus','Phe':'Phoenix','Pic':'Pictor','Psc':'Pisces','PsA':'Piscis Austrinus','Pup':'Puppis','Pyx':'Pyxis','Ret':'Reticulum','Sge':'Sagitta','Sgr':'Sagittarius','Sco':'Scorpius','Scl':'Sculptor','Sct':'Scutum','Ser':'Serpens','Sex':'Sextans','Tau':'Taurus','Tel':'Telescopium','Tri':'Triangulum','TrA':'Triangulum Australe','Tuc':'Tucana','UMa':'Ursa Major','UMi':'Ursa Minor','Vel':'Vela','Vir':'Virgo','Vol':'Volans','Vul':'Vulpecula'}
E_={'And':'the chained princess','Ant':'the air pump','Aps':'the bird of paradise','Aqr':'the water carrier','Aql':'the eagle','Ara':'the altar','Ari':'the ram','Aur':'the charioteer','Boo':'the herdsman','Cae':'the chisel','Cam':'the giraffe','Cnc':'the crab','CVn':'the hunting dogs','CMa':'the great dog','CMi':'the little dog','Cap':'the sea goat','Car':'the keel of the ship Argo','Cas':'the queen','Cen':'the centaur','Cep':'the king','Cet':'the whale','Cha':'the chameleon','Cir':'the compasses','Col':'the dove','Com':"Berenice's hair",'CrA':'the southern crown','CrB':'the northern crown','Crv':'the crow','Crt':'the cup','Cru':'the Southern Cross','Cyg':'the swan','Del':'the dolphin','Dor':'the goldfish','Dra':'the dragon','Equ':'the little horse','Eri':'the river','For':'the furnace','Gem':'the twins','Gru':'the crane','Her':'the hero Hercules','Hor':'the clock','Hya':'the water snake','Hyi':'the little water snake','Ind':'the Indian','Lac':'the lizard','Leo':'the lion','LMi':'the little lion','Lep':'the hare','Lib':'the scales','Lup':'the wolf','Lyn':'the lynx','Lyr':'the lyre','Men':'Table Mountain','Mic':'the microscope','Mon':'the unicorn','Mus':'the fly','Nor':"the carpenter's square",'Oct':'the octant','Oph':'the serpent bearer','Ori':'the hunter','Pav':'the peacock','Peg':'the winged horse','Per':'the hero Perseus','Phe':'the phoenix','Pic':"the painter's easel",'Psc':'the fishes','PsA':'the southern fish','Pup':'the stern of the ship Argo','Pyx':"the ship's compass",'Ret':'the eyepiece net','Sge':'the arrow','Sgr':'the archer','Sco':'the scorpion','Scl':'the sculptor','Sct':'the shield','Ser':'the serpent','Sex':'the sextant','Tau':'the bull','Tel':'the telescope','Tri':'the triangle','TrA':'the southern triangle','Tuc':'the toucan','UMa':'the great bear (with the Big Dipper)','UMi':'the little bear','Vel':'the sails of the ship Argo','Vir':'the maiden','Vol':'the flying fish','Vul':'the fox'}
back={v:k for k,v in N.items()}
# names of stars that Wikidata files under their own name, and the names people know for others: con.Bayer=name
P="""And.Alpha=Alpheratz And.Beta=Mirach And.Gamma=Almach Aqr.Alpha=Sadalmelik Aqr.Beta=Sadalsuud Aqr.Delta=Skat Aql.Alpha=Altair Aql.Beta=Alshain Aql.Gamma=Tarazed Ari.Alpha=Hamal Ari.Beta=Sheratan Ari.41=Bharani Aur.Alpha=Capella Aur.Beta=Menkalinan Aur.Iota=Hassaleh Aur.Theta=Mahasim Boo.Alpha=Arcturus Boo.Epsilon=Izar Boo.Eta=Muphrid Boo.Gamma=Seginus Boo.Beta=Nekkar CVn.Alpha=Cor_Caroli CVn.Beta=Chara CMa.Alpha=Sirius CMa.Beta=Mirzam CMa.Delta=Wezen CMa.Epsilon=Adhara CMa.Zeta=Furud CMa.Eta=Aludra CMi.Alpha=Procyon CMi.Beta=Gomeisa Cnc.Alpha=Acubens Cap.Delta=Deneb_Algedi Cap.Alpha=Algedi Cap.Beta=Dabih Car.Alpha=Canopus Car.Beta=Miaplacidus Car.Epsilon=Avior Car.Iota=Aspidiske Cas.Alpha=Schedar Cas.Beta=Caph Cas.Delta=Ruchbah Cas.Epsilon=Segin Cas.Eta=Achird Cen.Alpha=Rigil_Kentaurus Cen.Beta=Hadar Cen.Theta=Menkent Cen.Gamma=Muhlifain Cep.Alpha=Alderamin Cep.Beta=Alfirk Cep.Gamma=Errai Cet.Alpha=Menkar Cet.Beta=Diphda Col.Alpha=Phact Col.Beta=Wazn CrB.Alpha=Alphecca CrB.Beta=Nusakan Crv.Alpha=Alchiba Crv.Gamma=Gienah Crv.Beta=Kraz Crv.Delta=Algorab Cru.Alpha=Acrux Cru.Beta=Mimosa Cru.Gamma=Gacrux Cru.Delta=Imai Cyg.Alpha=Deneb Cyg.Beta=Albireo Cyg.Gamma=Sadr Cyg.Epsilon=Aljanah Cyg.Delta=Fawaris Del.Alpha=Sualocin Del.Beta=Rotanev Dra.Alpha=Thuban Dra.Beta=Rastaban Dra.Gamma=Eltanin Dra.Eta=Athebyne Dra.Iota=Edasich Dra.Delta=Altais Eri.Alpha=Achernar Eri.Beta=Cursa Eri.Gamma=Zaurak Eri.Theta=Acamar Gem.Alpha=Castor Gem.Beta=Pollux Gem.Gamma=Alhena Gem.Epsilon=Mebsuta Gem.Mu=Tejat Gem.Eta=Propus Gem.Delta=Wasat Gru.Alpha=Alnair Gru.Beta=Tiaki Her.Alpha=Rasalgethi Her.Beta=Kornephoros Her.Delta=Sarin Hya.Alpha=Alphard Leo.Alpha=Regulus Leo.Beta=Denebola Leo.Gamma=Algieba Leo.Delta=Zosma Leo.Theta=Chertan Leo.Zeta=Adhafera Leo.Mu=Rasalas Lep.Alpha=Arneb Lep.Beta=Nihal Lib.Alpha=Zubenelgenubi Lib.Beta=Zubeneschamali Lib.Sigma=Brachium Lyr.Alpha=Vega Lyr.Beta=Sheliak Lyr.Gamma=Sulafat Oph.Alpha=Rasalhague Oph.Beta=Cebalrai Oph.Delta=Yed_Prior Oph.Epsilon=Yed_Posterior Oph.Eta=Sabik Ori.Alpha=Betelgeuse Ori.Beta=Rigel Ori.Gamma=Bellatrix Ori.Delta=Mintaka Ori.Epsilon=Alnilam Ori.Zeta=Alnitak Ori.Kappa=Saiph Ori.Lambda=Meissa Pav.Alpha=Peacock Peg.Alpha=Markab Peg.Beta=Scheat Peg.Gamma=Algenib Peg.Epsilon=Enif Peg.Zeta=Homam Peg.Eta=Matar Per.Alpha=Mirfak Per.Beta=Algol Phe.Alpha=Ankaa Psc.Alpha=Alrescha PsA.Alpha=Fomalhaut Pup.Zeta=Naos Pup.Rho=Tureis Sgr.Alpha=Rukbat Sgr.Gamma=Alnasl Sgr.Delta=Kaus_Media Sgr.Epsilon=Kaus_Australis Sgr.Lambda=Kaus_Borealis Sgr.Sigma=Nunki Sgr.Zeta=Ascella Sgr.Pi=Albaldah Sco.Alpha=Antares Sco.Beta=Acrab Sco.Delta=Dschubba Sco.Lambda=Shaula Sco.Theta=Sargas Sco.Upsilon=Lesath Sco.Epsilon=Larawag Ser.Alpha=Unukalhai Tau.Alpha=Aldebaran Tau.Beta=Elnath Tau.Epsilon=Ain Tau.Zeta=Tianguan Tau.Eta=Alcyone Tau.27=Atlas Tau.17=Electra Tau.20=Maia Tau.23=Merope TrA.Alpha=Atria UMa.Alpha=Dubhe UMa.Beta=Merak UMa.Gamma=Phecda UMa.Delta=Megrez UMa.Epsilon=Alioth UMa.Zeta=Mizar UMa.Eta=Alkaid UMa.Iota=Talitha UMa.80=Alcor UMa.Lambda=Tania_Borealis UMa.Mu=Tania_Australis UMa.Nu=Alula_Borealis UMa.Xi=Alula_Australis UMi.Alpha=Polaris UMi.Beta=Kochab UMi.Gamma=Pherkad Vel.Gamma=Regor Vel.Lambda=Suhail Vel.Kappa=Markeb Vel.Delta=Alsephina Vir.Alpha=Spica Vir.Gamma=Porrima Vir.Epsilon=Vindemiatrix Vir.Delta=Minelauva Vir.Beta=Zavijava"""
prop={}; known={}
for w in P.split():
    k,v=w.split('='); prop[k]=v.replace('_',' '); known[v.replace('_',' ')]=k
known.update({'Blaze Star':None,'Telum':'Sge.Gamma','Paradys':'Aps.Alpha','Lang-Exster':'Tuc.Alpha','Tusizuo':'Her.109','HR Delphini':'Del.Nova','mu. Cen':'Cen.Mu','tet Sco':'Sco.Theta','γ² Volantis':'Vol.Gamma','Mu² Scorpii':'Sco.Mu2','Omega¹ Scorpii':'Sco.Omega1','Atlas':'Tau.27'})
blank={'HIP 21421':'Tau.Alpha','HIP 37826':'Gem.Beta','HIP 33579':'CMa.Epsilon','HIP 14576':'Per.Beta','HIP 97165':'Cyg.Delta','HIP 10064':'Tri.Beta','HIP 100345':'Cap.Beta','HIP 27288':'Lep.Zeta','HIP 7607':'And.Upsilon Per','HIP 103227':'Ind.Beta','HIP 110991':'Cep.Delta','HIP 111497':'Aqr.Eta','HIP 88771':'Oph.72','HIP 21589':'Tau.90','HIP 21402':'Tau.88','HIP 20648':'Tau.Delta3'}
extra=[('Ari.Gamma',28.3826,19.2939,3.88,-0.04,19.9),('Cir.Gamma',230.8446,-59.3208,4.51,0.19,7.3),('CrB.Gamma',235.6857,26.2956,3.84,0.0,22.3),('Dra.Nu',263.05,55.18,4.13,0.25,33.0),('Hya.Theta',138.5911,2.3143,3.89,-0.06,25.3),('Lyr.Zeta',281.1932,37.6051,4.36,0.19,21.0),('Lyr.Epsilon',281.0847,39.6701,3.9,0.16,20.0),('Per.Iota',47.2667,49.6133,4.05,0.6,94.9),('Psc.Alpha',30.5117,2.7638,3.82,0.03,21.7),('Psc.Omega',359.8279,6.8633,4.03,0.42,31.3),('Ser.Delta',233.7006,10.5392,3.80,0.26,14.3),('UMi.Eta',244.3763,75.7553,4.95,0.37,33.6),('Vul.13',298.3654,24.0796,4.57,-0.06,9.9),('Men.Alpha',92.5603,-74.7530,5.09,0.71,98.1),('Lyn.15',104.3190,58.4228,4.35,0.85,18.3),('Lyn.21',111.6785,49.2115,4.61,-0.02,11.9),('Vel.Delta',131.1759,-54.7088,1.96,0.04,40.5),('Eri.Theta',44.5653,-40.3047,2.88,0.13,20.2),('Car.Upsilon',146.7755,-65.0720,2.97,0.29,2.3),('Mus.Beta',191.5702,-68.1081,3.05,-0.18,9.6)]
S=[];key={}
drop={'Blaze Star','R Horologii','Chi Cygni','HR Delphini','R Leonis','Mira','47 Tucanae'}
for s in st.values():
    nm=s['name'].strip(); nm=nm[:-2] if nm.endswith(' A') else nm
    if nm in drop: continue
    c=back.get(s['con']); k=None
    if s['h'] in blank: k=blank[s['h']]; c=k.split('.')[0]
    elif nm in known and known[nm]: k=known[nm]; c=k.split('.')[0]
    elif nm:
        t=nm.split(' ')[0].replace('¹','1').replace('²','2'); k=(c or '?')+'.'+t
    s['name']=nm; s.update(c=c,k=k); S.append(s)
for k,ra,de,v,bv,p in extra: S.append(dict(h='',v=v,ra=ra,dec=de,bv=bv,p=p,c=k.split('.')[0],k=k,name=''))
def vec(s): r,d=math.radians(s['ra']),math.radians(s['dec']); return (math.cos(d)*math.cos(r),math.cos(d)*math.sin(r),math.sin(d))
for s in S: s['x']=vec(s)
has=[s for s in S if s['c']]
for s in S:
    if not s['c']: s['c']=max(has,key=lambda t:sum(a*b for a,b in zip(t['x'],s['x'])))['c']
S.sort(key=lambda s:s['v'])
T=[]
for s in S:
    for u in T:
        if sum(a*b for a,b in zip(u['x'],s['x']))>math.cos(math.radians(.012)):
            if not u['k'] or s['name']=='' and s['k'] in ('Men.Alpha',): u['k']=s['k']; u['name']=''
            break
    else: T.append(s)
S=T
for i,s in enumerate(S): s['i']=i; (key.setdefault(s['k'],i) if s['k'] else None)
def find(tok,con):
    if '.' in tok: con,tok=tok.split('.')
    for t in (tok,tok+'1',tok+'2',tok+'1,2'):
        if con+'.'+t in key: return key[con+'.'+t]
    return None
# the figures, drawn for Almanac
F=open(os.path.join(os.path.dirname(os.path.abspath(__file__)),'figures.txt'),encoding='utf8').read().strip().split('\n')
out=[];bad=[]
seen=set()
for l in F:
    c,ls=l.split(':',1); seen.add(c); segs=[]
    for path in ls.split(';'):
        ids=[]
        for t in path.split():
            i=find(t,c)
            if i is None: bad.append(c+'.'+t)
            else: ids.append(i)
        if len(ids)>1: segs.append(','.join(map(str,ids)))
    members=[s for s in S if s['c']==c][:12] ; w=[10**(-0.25*s['v']) for s in members]; x=[sum(a*s['x'][k] for a,s in zip(w,members)) for k in range(3)]
    if not members: bad.append('no stars '+c); continue
    n=math.sqrt(sum(a*a for a in x)); ra=math.degrees(math.atan2(x[1],x[0]))%360; de=math.degrees(math.asin(x[2]/n))
    out.append(f"{c}|{N[c]}|{E_[c]}|{ra:.1f}|{de:.1f}|{';'.join(segs)}")
print('unresolved:',bad,'missing cons:',set(N)-seen)
def full(s):
    if not s['k'] or s['k'].startswith('?'): return s['name'] if s['name'] and not s['name'].startswith('HD') else ''
    c,t=s['k'].split('.'); b=(t if t.endswith('Per') and False else t)
    return 'Upsilon Andromedae' if s['k']=='And.Upsilon Per' else b+' '+G.get(c,'') if len(s['name'].split(' '))<=3 or s['h'] in blank else s['name']
rows=[]
for s in S:
    p=prop.get(s['k'],'') ; f=full(s); d=round(3261.56/s['p']) if s['p'] and s['p']>0.8 else 0
    if s['p'] and s['p']>100: d=round(3261.56/s['p'],1)
    rows.append(f"{s['ra']:.3f}|{s['dec']:.3f}|{s['v']:.2f}|{'' if s['bv'] is None else round(s['bv'],2)}|{d or ''}|{s['c']}|{p}|{f}")
t='\n'.join([str(len(rows))]+rows+out)
o=sys.argv[2]; open(o,'wb').write(gzip.compress(t.encode('utf8'),9,mtime=0)); print(len(rows),'stars',len(out),'figures',os.path.getsize(o),'bytes')
for s in S[:12]: print(rows[s['i']])
