export class DtoWrapper {
}
export class EmptyDto {
}
export class TextTransferDto {
    constructor(text, typeText) {
        this.Text = text;
        this.TypeText = typeText;
    }
}
export class CtrlAltDelDto {
}
export class FileDto {
    constructor(buffer, fileName, messageId, endOfFile, startOfFile, destination = null) {
        this.Destination = destination;
        this.Buffer = buffer;
        this.FileName = fileName;
        this.MessageId = messageId;
        this.EndOfFile = endOfFile;
        this.StartOfFile = startOfFile;
    }
}
export class FileListDto {
    constructor(files) {
        this.Files = files;
    }
}
export class FolderListRequestDto {
    constructor(path, includeFiles = false) {
        this.Path = path || "";
        this.IncludeFiles = includeFiles;
    }
}
export class KeyDownDto {
    constructor(key) {
        this.Key = key;
    }
}
export class KeyPressDto {
    constructor(key) {
        this.Key = key;
    }
}
export class KeyUpDto {
    constructor(key) {
        this.Key = key;
    }
}
export class MouseDownDto {
    constructor(button, percentX, percentY) {
        this.Button = button;
        this.PercentX = percentX;
        this.PercentY = percentY;
    }
}
export class MouseMoveDto {
    constructor(percentX, percentY) {
        this.PercentX = percentX;
        this.PercentY = percentY;
    }
}
export class MouseUpDto {
    constructor(button, percentX, percentY) {
        this.Button = button;
        this.PercentX = percentX;
        this.PercentY = percentY;
    }
}
export class MouseWheelDto {
    constructor(deltaX, deltaY) {
        this.DeltaX = deltaX;
        this.DeltaY = deltaY;
    }
}
export class PrivacyScreenDto {
    constructor(enabled) {
        this.Enabled = enabled;
        this.Supported = true;
        this.Message = null;
    }
}
/** Formato da imagem (experimental): "jpeg" ou "h264". */
export class VideoCodecDto {
    constructor(codec, requestKeyFrame) {
        this.Codec = codec;
        this.RequestKeyFrame = requestKeyFrame;
        this.Encoder = null;
        this.Message = null;
    }
}
export class SelectScreenDto {
    constructor(displayName) {
        this.DisplayName = displayName;
    }
}
export class FrameReceivedDto {
    constructor(timestamp) {
        this.Timestamp = timestamp;
    }
}
export class TapDto {
    constructor(percentX, percentY) {
        this.PercentX = percentX;
        this.PercentY = percentY;
    }
}
export class ToggleAudioDto {
    constructor(toggleOn, opus = false) {
        this.ToggleOn = toggleOn;
        this.Opus = opus;
    }
}
export class ToggleBlockInputDto {
    constructor(toggleOn) {
        this.ToggleOn = toggleOn;
    }
}
export class WindowsSessionsDto {
}
//# sourceMappingURL=Dtos.js.map