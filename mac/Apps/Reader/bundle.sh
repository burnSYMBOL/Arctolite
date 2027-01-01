CAT=public.app-category.books
# Offered in "Open With" for all of these; never made the app they open with by itself (rank Alternate, like the others).
EXTS="PDF:pdf EPUB:epub Comic:cbz,cbr,cb7,cbt Kindle:mobi,azw3,azw,prc FictionBook:fb2,fbz Text:txt,md,markdown"
# The web panel ebooks are shown in (Kit/WebPane.cs).
after() { mkdir -p "$1/Frameworks"; Kit/Native/build.sh "$1/Frameworks" || exit 1; }
