CAT=public.app-category.photography
EXTS="Picture:jpg,jpeg,jpe,jfif,png,gif,bmp,dib,tif,tiff,ico,webp,heic,heif,hif,avif,jxl,dds Raw:arw,cr2,cr3,nef,orf,rw2,dng,raf,pef,srw,nrw,erf,3fr,kdc,mrw"
WHYPHOTOS="Arctolite Photos shows your Photos library, read only, when you turn that on in its settings."
# macOS keeps freed big blocks (a 100-megapixel photo is 400 MB) in case they are needed again; a photo viewer gives them back at once.
EXTRA="<key>NSPhotoLibraryUsageDescription</key><string>$WHYPHOTOS</string><key>LSEnvironment</key><dict><key>MallocLargeCache</key><string>0</string></dict>"
