import type { T } from "./bridge";

const fields: Record<string, string> = {
  GazeRestOffsetX: "视线水平基线",
  GazeRestOffsetY: "视线垂直基线",
  BlinkOpenThreshold: "睁眼阈值",
  BlinkClosedThreshold: "闭眼阈值",
  OpennessBias: "眼睑开度偏移",
  GazeGainUp: "上视增益",
  GazeGainDown: "下视增益",
  NoseSneer: "皱鼻",
  BrowInnerUp: "眉心上抬",
  BrowDown: "压眉",
  MouthClose: "闭嘴",
  MouthLowerDown: "下唇下拉",
  JawOpen: "张嘴",
  MouthUpperUp: "上唇上抬",
  MouthShrugUpper: "上唇耸起",
  MouthFunnel: "拢唇",
  MouthRollUpper: "上唇内卷",
  JawRight: "下巴右移",
  MouthShrugLower: "下唇耸起",
  MouthRollLower: "下唇内卷",
  MouthSmile: "微笑",
  MouthPress: "抿嘴",
  MouthDimple: "酒窝",
  MouthLeft: "嘴部左移",
  JawForward: "下巴前伸",
  EyeSquint: "眯眼",
  MouthFrown: "嘴角下垂",
  CheekSquint: "提颊",
  BrowOuterUp: "眉尾上抬",
  JawLeft: "下巴左移",
  MouthStretch: "嘴角拉伸",
  MouthPucker: "撅嘴",
  CheekPuff: "鼓腮",
  EyeWide: "睁大眼睛",
  MouthRight: "嘴部右移",
  TongueOut: "吐舌",
  Offset: "基线",
  Deadzone: "死区",
  Gain: "增益",
  Gamma: "曲线指数",
};

export function fieldLabel(field: string, t: T) {
  const [name, property] = field.split(".");
  const side = name.endsWith("L") ? "左" : name.endsWith("R") ? "右" : "";
  const label = side + fields[side ? name.slice(0, -1) : name];
  return t(
    field.replace(/([a-z])([A-Z])/g, "$1 $2").replace(".", " · "),
    label + (property ? " · " + fields[property] : ""),
  );
}
