CAT=public.app-category.productivity
ROLE=Editor
EXTS="Text:txt,text,log,csv,tsv Markdown:md,markdown,mdown,mkd Code:cs,js,mjs,ts,tsx,jsx,json,css,scss,html,htm,xml,yml,yaml,toml,ini,cfg,conf,sh,bash,zsh,py,rb,go,rs,swift,kt,java,c,h,cpp,hpp,m,mm,lua,php,sql,ps1,bat,diff,patch,tex"
after() { Kit/Native/build.sh "$1/Frameworks"; }
