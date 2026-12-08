a=split(getArgument(),"\n");
if (a.length!=3) exit("Missing image or measurement shortcut.");
if (!File.isDirectory(a[2]))
    exit("Measurement inbox is unavailable. No measurement was enabled.");
open(a[0]);
sourceDir=getInfo("image.directory");
sourceName=getInfo("image.filename");
if (sourceDir=="" || sourceName=="") exit("Could not confirm the original archived image.");
if (sourceDir+sourceName!=a[0])
    exit("Opened image does not match the archived image. No measurement was enabled.");
Property.set("labArchive.sourcePath",sourceDir+sourceName);
Property.set("labArchive.resultSpool",a[2]);
Property.set("labArchive.imageId",d2s(getImageID(),0));
call("ij.IJ.runPlugIn","ij.plugin.MacroInstaller",a[1]);
showStatus("Lab Archive: select an area, then press F8 to measure and save CSV");
