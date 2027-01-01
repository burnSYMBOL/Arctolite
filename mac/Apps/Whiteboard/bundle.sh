CAT=public.app-category.productivity
ROLE=Editor
EXTS="Whiteboard:arcboard Picture:png,jpg,jpeg,gif,bmp,tif,tiff,webp,heic,heif"
after() { Kit/Native/build.sh "$1/Frameworks"; }
