# Purpose
This application attemps to recreate the memory leak seen in the renderer when navigating between displays.

The code is inspired by the product code, but simplified in most areas and exaggerated in amount of updates per seconds.

# Running the repro

Go to either repro page
![image](https://github.com/user-attachments/assets/40f60350-0416-483b-96f6-0139872b4185)

Click the toggle navigation to start navigating every 10 seconds. Click again to stop navigation
![image](https://github.com/user-attachments/assets/3c722408-5910-4ebc-9746-3377e8437110)

# Configuration
In the repro pages, adjust the textCount. I try to adjust it so that the browser task manager comes down to at least ~50% CPU usage at some point. Usually that means having one display that is averaging close to full CPU load and one display that has half as many texts.

In ReproComponentBase.razor.cs it is possible to update how the 'display' looks and the textUpdateInterval, navigation delay etc.

![image](https://github.com/user-attachments/assets/1d15c1d7-12c5-4997-9972-ef14449a425f)

# NOTE
The repro seems to only leak memory until the application gets minimized/hidden for some time. Then the memory use seems to stabilize. I am not confident it's a perfect repro of our issue, but the issue seen with increasing memory specifically in the renderer suggests it's worth looking at. Personally I have observed the memory use going from 200MB to 1.2GB, the blink_gc memory use reaching over 800 MB._ 

