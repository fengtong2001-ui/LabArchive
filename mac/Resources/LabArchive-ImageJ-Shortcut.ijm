macro "Lab Archive - Measure and Save [F8]" {
// Measure the active image itself; shared Results is never read or changed.
if (nImages==0) exit("Open and activate a saved image first.");
// Resolve the saved source, not the mutable ImageJ window title.
spool=Property.get("labArchive.resultSpool");
if (spool=="" || spool=="null" || !File.isDirectory(spool))
    exit("Start this image from Lab Archive before measuring. No result was written.");
if (Property.get("labArchive.imageId")!=d2s(getImageID(),0))
    exit("This window is not the image originally opened by Lab Archive. Reopen the saved image.");
if (!endsWith(spool,"/")) spool=spool+"/";
title=getInfo("image.filename");
dir=getInfo("image.directory");
if (dir=="" || title=="" || !File.isDirectory(dir) || !File.exists(dir+title) || File.isDirectory(dir+title))
    exit("Open the saved image directly from its experiment folder.");
if (Property.get("labArchive.sourcePath")!=dir+title)
    exit("This image now points to a different saved file. Reopen the original archived image.");
typ=selectionType();
if (typ>4 && typ!=9) exit("Select an area ROI, or remove the selection to measure the full plane.");
getStatistics(area,mean,lo,hi,sd);
if (isNaN(area-area) || area<=0 || isNaN(mean-mean) || isNaN(lo-lo) || isNaN(hi-hi) || isNaN(sd-sd))
    exit("No finite statistics for this selection. No measurement was queued.");
getPixelSize(unit,pw,ph);
Stack.getPosition(ch,z,frame);
scope="whole-plane";
if(typ>=0) scope="area-roi";
out="";
for(k=0;k<30;k++){
    candidate=spool+"measurement-"+d2s(getTime(),0)+"-"+d2s(floor(random()*10000000),0)+".csv";
    if (!File.exists(candidate) && !File.exists(candidate+".part")){out=candidate;k=30;}
}
if(out=="") exit("Could not choose a new CSV name.");
q=fromCharCode(34);
row=q+replace(title,q,q+q)+q+","+scope+","+ch+","+z+","+frame+","+q+replace(unit,q,q+q)+q+","+area+","+mean+","+lo+","+hi+","+sd;
tmp=out+".part";
File.saveString("Image,Scope,Channel,Slice,Frame,LengthUnit,Area,Mean,Min,Max,StdDev\n"+row+"\n",tmp);
if (!File.exists(tmp) || File.length(tmp)==0 || !File.rename(tmp,out))
    exit("Could not queue the measurement for Lab Archive.");
print("Queued: "+out);
showStatus("Lab Archive: measurement queued for checked filing");
}
