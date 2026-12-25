// Never creates a web view, opens a print panel or starts a print job.
import Foundation

@main struct WorksheetPageTests {
    static func main() throws {
        var checks=0
        func check(_ condition: Bool, _ reason: String) {
            precondition(condition, reason)
            checks += 1
        }
        let settings: [String:Any] = ["orientation":"landscape","top":0.625,"bottom":1.25,
                                       "left":0.5,"right":0.7,"blackAndWhite":true]
        let page = try WorksheetPageSettings(settings)
        check(page.landscape && page.blackAndWhite, "orientation and colour mode")
        check(page.top == 0.625 && page.bottom == 1.25, "top and bottom")
        check(page.left == 0.5 && page.right == 0.7, "sides")
        check(try WorksheetPageSettings(page.fields) == page, "round trip")
        let wide = page.paperMargins
        check(wide.top == 45 && wide.bottom == 90, "inches to points")
        check(wide.left == 36 && abs(wide.right - 50.4) < 1e-8, "fractional points")
        check(page.fits(width:842,height:595), "room on landscape A4")
        check(!page.fits(width:84,height:595), "left and right too wide")
        check(!page.fits(width:595,height:135), "top and bottom too tall")
        check(page.printableHTML("CONTENTS").hasSuffix("CONTENTS"), "table remains complete")
        check(page.printableHTML("CONTENTS").contains("!important"), "monochrome applied")
        for (key,value) in [("top",true),("bottom",Double.nan),("left",101),("right",-0.1),
                            ("blackAndWhite",0),("orientation","north"),("left","0.5")] as [(String,Any)] {
            var invalid=settings
            invalid[key]=value
            check((try? WorksheetPageSettings(invalid)) == nil, "reject invalid \(key)")
        }
        let en=Locale(identifier:"en_GB"), fr=Locale(identifier:"fr_FR")
        for text in ["", "-", "NaN", "Infinity", "-0.5", "0.7in", "1.2.3", "1,000", "101", "1e3"] {
            check(WorksheetPageSettings.parseMargin(text,locale:en)==nil, "reject \(text)")
        }
        check(WorksheetPageSettings.parseMargin(" 0.7 ",locale:en)==0.7, "trim")
        check(WorksheetPageSettings.parseMargin("0,75",locale:fr)==0.75, "decimal comma")
        check(WorksheetPageSettings.parseMargin(".75",locale:en)==0.75, "leading decimal point")
        check(WorksheetPageSettings.parseMargin("0",locale:en)==0, "zero margin")
        let value=0.6666666666666666
        for locale in [en,fr] {
            let text=WorksheetPageSettings.marginText(value,locale:locale)
            check(WorksheetPageSettings.parseMargin(text,locale:locale)==value,"unchanged margin keeps precision")
        }
        var normal=settings
        normal["orientation"]="portrait"
        normal["blackAndWhite"]=false
        normal["top"]=0
        let portrait=try WorksheetPageSettings(normal)
        check(!portrait.landscape && !portrait.blackAndWhite, "portrait and colour")
        check(portrait.printableHTML("CONTENTS")=="CONTENTS", "colour keeps original markup")
        check(portrait.paperMargins.top==18 && portrait.top==0, "page heading has room without altering Excel margin")
        print("PASS \(checks) worksheet page setup checks")
    }
}
