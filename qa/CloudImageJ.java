// Headless entry using ImageJ's actual Opener, image registry and macro interpreter.
import ij.IJ;
import ij.ImagePlus;
import ij.ImageStack;
import ij.process.ByteProcessor;
import ij.WindowManager;
import ij.gui.Line;
import ij.gui.Roi;
import ij.io.Opener;
import ij.macro.Interpreter;
import ij.measure.ResultsTable;
import java.nio.file.*;
class CloudImageJ {
 public static void main(String[] args) throws Exception {
   Path macro=Path.of(args[0]);
   String cfg=args[1];
   String title=args[2];
   ImagePlus image=new Opener().openImage(args[3]);
   if (image == null) throw new RuntimeException("Image not opened");
   Interpreter.batchMode=true;
   var initialInfo=image.getOriginalFileInfo();
   if(args.length>4){
     ImagePlus unrelated=new Opener().openImage(args[4]);
     if(unrelated==null) throw new RuntimeException("Second image not opened");
     Interpreter.addBatchModeImage(unrelated);
     if(cfg.equals("REDIRECTED_FILE")) image.setFileInfo(unrelated.getOriginalFileInfo());
   }
   if(!title.equals("-")) image.setTitle(title);
   if(cfg.equals("HYPERSTACK")) {
     var sourceInfo=image.getOriginalFileInfo();
     ImageStack stack=new ImageStack(2,2);
     for(int plane=1;plane<=8;plane++){
       byte pixel=(byte)(plane*10);
       stack.addSlice(new ByteProcessor(2,2,new byte[]{pixel,pixel,pixel,pixel},null));
     }
     image.setStack(stack,2,2,2);
     image.setFileInfo(sourceInfo);
     image.setOpenAsHyperStack(true);
     image.setPositionWithoutUpdate(2,1,2);
   }
   if(cfg.equals("CALIBRATED_ROI")) {
     image.getCalibration().pixelWidth=0.5;
     image.getCalibration().pixelHeight=3;
     image.getCalibration().setUnit("um");
     image.setRoi(new Roi(0,0,1,1));
   }
   if(cfg.equals("ROI")) image.setRoi(new Roi(0,0,1,1));
   if(cfg.equals("LINE")) image.setRoi(new Line(0,0,1,1));
   if(cfg.equals("MISSING")) Files.delete(Path.of(args[3]));
   if(cfg.equals("REPLACED_PARENT")) {
     Path original=Path.of(args[3]);
     Path parent=original.getParent();
     Path saved=parent.resolveSibling("原目录已移走");
     Files.move(parent,saved);
     Files.createDirectory(parent);
     Files.writeString(original,"P2\n2 2\n255\n5 5 5 5\n");
   }

   if(args.length>5&&!args[5].equals("-")) {
     image.setProp("labArchive.resultSpool",args[5]);
     image.setProp("labArchive.sourcePath",initialInfo.directory+initialInfo.fileName);
     image.setProp("labArchive.imageId",Integer.toString(cfg.equals("WRONG_IMAGE") ? image.getID()-777 : image.getID()));
   }
   Interpreter.addBatchModeImage(image);
   WindowManager.setTempCurrentImage(image);
   ResultsTable rt=ResultsTable.getResultsTable();
   rt.incrementCounter();
   rt.addValue("Mean",2.5);
   System.out.println("ENGINE="+IJ.getVersion()+" TITLE="+image.getTitle()+" CASE="+cfg);
   try { new Interpreter().run(Files.readString(macro)); }
   finally {
     if(rt.size()!=1||rt.getValue("Mean",0)!=2.5) throw new IllegalStateException("Shared Results was altered");
     System.out.println("RESULTS_UNCHANGED=2.5");
   }
 }
}
