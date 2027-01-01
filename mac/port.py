#!/usr/bin/env python3
"""Copies one Windows app's source to the Mac and does the renames that are always the same.  port.py <from.cs> <to.cs>
What it can't do (mouse and touch events, WPF-only drawing) is left to compile errors."""
import re, sys
s = open(sys.argv[1]).read()
s = re.sub(r'^using (System\.Windows[\w.]*|[\w.]+ = System\.Windows[\w.]*);.*\n', '', s, flags=re.M)
s = re.sub(r'(?<![\w.])Theme\.(?=[A-Z])', 'Skin.', s)
s = s.replace('System.Windows.Shapes.', '').replace('System.Windows.Documents.', '').replace('System.Windows.Media.', '').replace('System.Windows.', '')
s = re.sub(r',? ?PanningMode = PanningMode\.\w+', '', s)
s = re.sub(r'protected override void OnRender\(DrawingContext (\w+)\)', r'public override void Render(DrawingContext \1)', s)
s = re.sub(r'base\.OnRender\(', 'base.Render(', s)
s = re.sub(r'\bMouseEnter \+=', 'PointerEntered +=', s); s = re.sub(r'\bMouseLeave \+=', 'PointerExited +=', s)
s = re.sub(r'RenderTransformOrigin = new Point\(([^()]*)\)', r'RenderTransformOrigin = new RelativePoint(\1, RelativeUnit.Relative)', s)
s = re.sub(r'(?:System\.Windows\.Documents\.)?Typography\.SetNumeralAlignment\([^;]*;\s*', '', s)
s = re.sub(r'\bnew SolidColorBrush\(', 'new SolidColorBrush(', s)
s = re.sub(r'\.GotKeyboardFocus\b', '.GotFocus', s); s = re.sub(r'\.LostKeyboardFocus\b', '.LostFocus', s)
s = re.sub(r'\bthis PC\'s\b', "this Mac's", s); s = re.sub(r'\bthis PC\b', 'this Mac', s); s = re.sub(r'\bthe PC\b', 'the Mac', s); s = re.sub(r'\byour PC\b', 'your Mac', s)
s = re.sub(r'^ *(SnapsToDevicePixels|FocusVisualStyle|UseLayoutRounding|AllowsTransparency|IsManipulationEnabled) = [^;]*;\n', '', s, flags=re.M)
open(sys.argv[2], 'w').write(s)
