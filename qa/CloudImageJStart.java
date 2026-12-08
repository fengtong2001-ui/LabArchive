// Run the shipped starter's non-GUI code with the original ImageJ.
import ij.IJ;
import ij.ImagePlus;
import ij.WindowManager;
import ij.io.Opener;
import ij.macro.Interpreter;
import java.nio.file.*;
class CloudImageJStart {
    private static String substitute(String program,String line,String replacement) {
        if(program.indexOf(line)<0 || program.indexOf(line)!=program.lastIndexOf(line))
            throw new IllegalStateException("Headless adapter does not recognize expected GUI statement");
        return program.replace(line,replacement);
    }
    public static void main(String[] a) throws Exception {
        String program=Files.readString(Path.of(a[0]));
        program=substitute(program,"open(a[0]);","print(\"Headless: preloaded by original ImageJ Opener\");");
        program=substitute(program,"call(\"ij.IJ.runPlugIn\",\"ij.plugin.MacroInstaller\",a[1]);","print(\"Headless: no GUI shortcut installer\");");
        ImagePlus source=new Opener().openImage(a[2]);
        if(source==null)throw new IllegalStateException("ImageJ opener failed");
        Interpreter.batchMode=true;
        Interpreter.addBatchModeImage(source);
        WindowManager.setTempCurrentImage(source);
        new Interpreter().run("setBatchMode(true);\n"+program,String.join("\n",a[3],a[1],a[4]));
        if(!a[4].equals(source.getProp("labArchive.resultSpool")) ||
           !a[2].equals(source.getProp("labArchive.sourcePath")) ||
           !Integer.toString(source.getID()).equals(source.getProp("labArchive.imageId")))
            throw new IllegalStateException("Archive binding properties are not correct");
        Interpreter.batchMode=true;
        Interpreter.addBatchModeImage(source);
        WindowManager.setTempCurrentImage(source);
        new Interpreter().run(Files.readString(Path.of(a[5])));
    }
}
