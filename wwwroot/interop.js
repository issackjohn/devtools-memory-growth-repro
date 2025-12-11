var graphics = graphics || {};
graphics.namespace = "http://www.w3.org/2000/svg";
graphics.svgRoot = null;
graphics.graphicDisplay = undefined;
let shadowRoot = null;
let svgElement = null;
let hostElement = null;

graphics.initializeShadowDOM = function () {
    if (shadowRoot) {
        return;
    }

    const graphicDisplay = document.getElementById('graphicDisplay');
    if (!graphicDisplay) {
        console.error("Could not find graphicDisplay container");
        return false;
    }

    // Create a host element BEFORE the graphicDisplay
    hostElement = document.createElement('div');
    hostElement.id = 'shadow-host';
    hostElement.style.width = '100%';
    hostElement.style.height = '100%';

    // Insert the host before graphicDisplay
    graphicDisplay.parentNode.insertBefore(hostElement, graphicDisplay);

    // Create shadow root
    shadowRoot = hostElement.attachShadow({ mode: 'open' });

    // Create style element for shadow DOM
    const style = document.createElement('style');
    style.textContent = `
        :host {
            display: block;
            width: 100%;
            height: 100%;
        }
        svg {
            width: 100%;
            height: 100%;
        }
        .nstext {
            user-select: none;
        }
        .measurement-reference {
            position: absolute;
            left: -9999px;
            visibility: hidden;
            overflow: hidden;
        }
    `;
    shadowRoot.appendChild(style);

    // Move the original graphicDisplay into shadow DOM
    shadowRoot.appendChild(graphicDisplay);
    graphics.graphicDisplay = graphicDisplay;
    // Store reference to the root SVG for future operations
    rootSvgElement = shadowRoot.querySelector('#rootReference');

    return true;
};

graphics.setGroupContent =
    function (elementId, data) {
        const svgRef = graphics.svgRoot.firstChild;
        const e = svgRef.getElementById(elementId);
        if (e == null) {
            console.log("Error cannot update non existing element id: " + elementId);
            return;
        }
        e.innerHTML = data;
    };

graphics.calculateTextMetrics =
    function (string, font, fontSize, fontWeight, fontStyle, maxWidth, maxHeight, lineHeight, baseLine) { // NOSONAR
        const graphicsDisplay = graphics.graphicDisplay;
        if (!graphicsDisplay) {
            throw new Error(`graphics.calculateTextMetrics -no graphicsDisplay found not found/initialized yet`);
        }

        const measureRoot = graphicsDisplay.lastChild;

        // If there are a sequence of more than one ' ' in the string only the first one is kept and the rest replaced with &nbsp;
        string = string.replace(
            /([ ]){2,}/g,
            function (m) {
                const keptBlank = m.substr(0, 1);
                const replacedBlanks = m.substr(1, m.length - 1).replace(/ /g, '\u00a0');
                return keptBlank + replacedBlanks;
            });

        let formattedText = string;

        // Metrics of string on one line
        let metrics = graphics.getTextMetrics(measureRoot, string, font, fontSize, fontWeight, fontStyle, lineHeight);

        // If maxWidth is specified and string is wider than maxWidth. (TextMode - multi lines)
        if (maxWidth > 0 && metrics.width > maxWidth) {
            formattedText = graphics.getFormattedText(measureRoot, string, font, fontSize, fontWeight, fontStyle, maxWidth, maxHeight, lineHeight);
            metrics = graphics.getTextMetrics(measureRoot, formattedText, font, fontSize, fontWeight, fontStyle, lineHeight);
        }

        // revert back from &nbsp; to space since it needs to be platform agnostic.
        formattedText = formattedText.replace(/\u00a0/g, ' ');

        const calculatedMetrics = {
            width: metrics.width,
            height: metrics.height,
            baseLine: baseLine,
            formattedString: formattedText,
            lineHeight: lineHeight,
        };

        return calculatedMetrics;
    };

graphics.getTextMetrics =
    function (measureRoot, string, font, fontSize, fontWeight, fontStyle, lineHeight) {

        let el = measureRoot.getElementById('mText');


        if (el == undefined) {
            el = document.createElementNS(graphics.namespace, 'text');
            el.setAttribute('id', 'mText')
            measureRoot.appendChild(el);
        }
        // Draw the text element containing tspans for each line, on the invisible measurement svg element to get the bounding box.
        el.setAttribute('font-family', font);
        el.setAttribute('font-size', `${fontSize}px`);
        el.setAttribute('font-weight', fontWeight);
        // Seems like removing this makes the width calculation more correct compared to PPA.
        // el.setAttribute('font-style', fontStyle);

        const lines = string.split('\n');

        if (lines.length == 1) {
            el.textContent = string;
        }
        else {
            let y = 0;
            for (let lix = 0; lix < lines.length; lix++) {
                y = lix * lineHeight;
                const text = lines[lix];
                let tspan = document.createElementNS(graphics.namespace, "tspan");
                tspan.setAttribute('x', 0);
                tspan.setAttribute('y', y);
                tspan.textContent = text;
                el.appendChild(tspan);
            }
        }

        let bBox = el.getBBox();
        bBox.width = Math.floor(bBox.width);
        if (lines.length > 1) {
            el.textContent = '';
        }

        return bBox;
    };

graphics.getFormattedText =
    function (measureRoot, string, font, fontSize, fontWeight, fontStyle, maxWidth, maxHeight, lineHeight) {
        if (string === '') {
            return string;
        }

        const EllipsisChar = '\u2026'; // '...'
        const Nbsp = '\u00a0'; // '&nbsp;'
        const Space = ' '; // '&nbsp;'

        const words = string.split(Space);
        let formattedText = '';
        let wix = 0;
        let currentLine = '';
        let lineCount = 0;

        // if single character check that it fits, if multi-character check that first character + ellipsis fits
        if (string.length === 1) {
            const singleCharMetrics = graphics.getTextMetrics(measureRoot, string, font, fontSize, fontWeight, fontStyle, lineHeight);
            if (singleCharMetrics.width > maxWidth) {
                console.error(`Font size ${fontSize}px is too large to fit ${string} in width ${maxWidth}px.`);
                return EllipsisChar;
            }
        } else {
            const firstCharMetrics = graphics.getTextMetrics(measureRoot, string[0] + EllipsisChar, font, fontSize, fontWeight, fontStyle, lineHeight);
            if (firstCharMetrics.width > maxWidth) {
                console.error(`Font size ${fontSize}px is too large to fit ${string[0] + EllipsisChar} in width ${maxWidth}px. Cannot format text.`);
                return EllipsisChar;
            }
        }

        while (wix < words.length) {
            // Calculate if adding the line to be produced is the last line that will fit within specified maxHeight.
            const lastLineDueToMaxHeight = graphics.isLastLineDueToMaxHeight(lineCount, lineHeight, maxHeight);

            // If the next word starts with new line then remove trailing space before concat.
            if (words[wix][0] === '\n') {
                currentLine = currentLine.trim();
            }

            currentLine += words[wix];

            // Trim &nbsp; from left
            currentLine = currentLine.replace(new RegExp(`^[${Nbsp}]+`), "");

            let measureLine = currentLine;

            // The last line due to max height should end with ellipsis (...) so include that in the calculation.
            if (lastLineDueToMaxHeight) {
                measureLine += EllipsisChar;
            }

            const metrics = graphics.getTextMetrics(measureRoot, measureLine, font, fontSize, fontWeight, fontStyle, lineHeight);

            if (metrics.width > maxWidth) {
                const lastSpaceIx = currentLine.lastIndexOf(Space);
                if (lastSpaceIx === -1 || lastLineDueToMaxHeight) {
                    // The current line contains one word and the word is too long or it's the last line due to maxHeight. Cut the line and add ellipsis.
                    for (let cix = currentLine.length; cix >= 0; cix--) {
                        currentLine = currentLine.substr(0, cix).trim() + EllipsisChar;
                        const cutMetrics = graphics.getTextMetrics(measureRoot, currentLine, font, fontSize, fontWeight, fontStyle, lineHeight);
                        if (cutMetrics.width <= maxWidth) {
                            wix++;
                            break;
                        }
                    }

                    // If it's the last line due to max height then stop processing
                    if (lastLineDueToMaxHeight) {
                        break;
                    }
                } else {
                    // There is at least one previous word on the line so remove last word and set as current line..
                    currentLine = currentLine.substr(0, currentLine.lastIndexOf(Space));
                }

                // Trim the end from nbsp:s
                currentLine = currentLine.replace(new RegExp(`[${Nbsp}]+$`), "");

                if (formattedText.length > 0) {
                    currentLine = `\n${currentLine}`;
                }

                formattedText += currentLine;
                lineCount++;
                currentLine = '';
            } else {
                // The line is shorter than max continue with next word.
                currentLine += Space;
                wix++;
            }
        }

        // Handle the last line
        if (currentLine.length > 0) {
            formattedText += `\n${currentLine}`;
        }

        return formattedText.trim();
    };

graphics.setSVGContent = function setSVGContent(data, width, height, backgroundBrushRef) { // NOSONAR

    const graphicsDisplay = graphics.graphicDisplay;
    const updateRoot = graphicsDisplay.firstChild;
    updateRoot.setAttribute('width', width);
    updateRoot.setAttribute('height', height);
    let transformGroup = updateRoot.getElementById("transformGroup");
    const svgRoot = transformGroup.firstChild;
    svgRoot.innerHTML = data;
    graphics.svgRoot = svgRoot;

    // Set background clip
    let backgroundClipPolygon = updateRoot.getElementById("backgroundClipPolygon");
    if (backgroundClipPolygon) {
        backgroundClipPolygon.setAttribute("points", `0 0 0 ${height} ${width} ${height} ${width} 0`);
    }


    svgRoot.removeAttribute('clip-path');
    if (navigator.userAgent.toLowerCase().indexOf('firefox') === -1) {
        // Not Firefox, set clipping to root element
        // No clipping for anchored mode.
        svgRoot.setAttribute('clip-path', "url('#backgroundClip')");
    }

    // Clear attributes
    svgRoot.removeAttribute("preserveAspectRatio");
    svgRoot.removeAttribute('x');
    svgRoot.removeAttribute('y');
    svgRoot.removeAttribute('width');
    svgRoot.removeAttribute('height');
    svgRoot.removeAttribute('viewBox');
    transformGroup.removeAttribute("transform");

    // assume we don't need resize observer

        // FreeResize presentationMode == 0 by default
    svgRoot.setAttribute('preserveAspectRatio', 'none');
    svgRoot.setAttribute('viewBox',`0 0 ${width} ${height}`);
    // Set background brush
    let backgroundRect = updateRoot.getElementById("backgroundRect");
    if (backgroundRect) {
        backgroundRect.setAttribute("fill", backgroundBrushRef);
    }
};

graphics.setGroupsContent =
    function (groupsContentKeys, groupsContentValues) {
        for(let i = 0; i < groupsContentKeys.length; i++) {
            this.setGroupContent(groupsContentKeys[i], groupsContentValues[i]);
        }
    }

// Display switching functionality
graphics.switchingInterval = null;
graphics.toggleDisplaySwitch = function (delay) {
    // Clear any existing interval
    if (graphics.switchingInterval) {
        clearInterval(graphics.switchingInterval);
        graphics.switchingInterval = null;
        return;
    }

    const currentUrl = window.location.pathname;
    const targetUrl = currentUrl.includes('repro1') ? '/repro2' : '/repro1';

    // First, ensure both pages are in history by navigating to the other page and back
    window.history.pushState({}, '', targetUrl);
    // Small delay to ensure the navigation is processed
    setTimeout(() => {
        window.history.pushState({}, '', currentUrl);

        // Now start the interval with forward/back as requested
        let fwd = true;
        graphics.switchingInterval = setInterval(() => {
            if (fwd) {
                window.history.forward();
            } else {
                window.history.back();
            }
            fwd = !fwd;
        }, delay);
    }, 100);
};