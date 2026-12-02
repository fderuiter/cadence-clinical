import { ArrowDown } from "./vectors/arrow-down.js";
import { ArrowUp } from "./vectors/arrow-up.js";
import { ArrowUpDown } from "./vectors/arrow-up-down.js";
import { BookOpen } from "./vectors/book-open.js";
import { Calendar } from "./vectors/calendar.js";
import { Camera } from "./vectors/camera.js";
import { Check } from "./vectors/check.js";
import { ChevronDown } from "./vectors/chevron-down.js";
import { ChevronLeft } from "./vectors/chevron-left.js";
import { ChevronRight } from "./vectors/chevron-right.js";
import { ChevronUp } from "./vectors/chevron-up.js";
import { AlertCircle } from "./vectors/circle-alert.js";
import { CheckCircle2 } from "./vectors/circle-check.js";
import { XCircle } from "./vectors/circle-x.js";
import { ClipboardList } from "./vectors/clipboard-list.js";
import { Clock } from "./vectors/clock.js";
import { Copy } from "./vectors/copy.js";
import { Download } from "./vectors/download.js";
import { ExternalLink } from "./vectors/external-link.js";
import { Eye } from "./vectors/eye.js";
import { FilePenLine, FileSignature } from "./vectors/file-pen-line.js";
import { FileText } from "./vectors/file-text.js";
import { FlaskConical } from "./vectors/flask-conical.js";
import { Folder } from "./vectors/folder.js";
import { Lock } from "./vectors/lock.js";
import { Unlock } from "./vectors/lock-open.js";
import { Mail } from "./vectors/mail.js";
import { MessageSquare } from "./vectors/message-square.js";
import { Mic } from "./vectors/mic.js";
import { Pause } from "./vectors/pause.js";
import { Phone } from "./vectors/phone.js";
import { Play } from "./vectors/play.js";
import { Plus } from "./vectors/plus.js";
import { RefreshCw } from "./vectors/refresh-cw.js";
import { RotateCcw } from "./vectors/rotate-ccw.js";
import { ShieldCheck } from "./vectors/shield-check.js";
import { Sparkles } from "./vectors/sparkles.js";
import { Stethoscope } from "./vectors/stethoscope.js";
import { Ticket } from "./vectors/ticket.js";
import { Trash2 } from "./vectors/trash-2.js";
import { TrendingUp } from "./vectors/trending-up.js";
import { AlertTriangle } from "./vectors/triangle-alert.js";
import { Upload } from "./vectors/upload.js";
import { Users } from "./vectors/users.js";
import { Video } from "./vectors/video.js";
import { Wallet } from "./vectors/wallet.js";
import {
  CLINICAL_ROUTE_ICON_NAMES,
  isClinicalRouteIconName,
} from "./iconNames.js";

export { CLINICAL_ROUTE_ICON_NAMES, isClinicalRouteIconName };

/**
 * Route-scoped clinical, eTMF, media, form status, and participant workflow icons.
 * Isolated from shellIcons.js so cold-boot and shell chunks only load boot icons.
 */
export const CLINICAL_ROUTE_ICONS = {
  "alert-circle": AlertCircle,
  "alert-triangle": AlertTriangle,
  "arrow-down": ArrowDown,
  "arrow-up": ArrowUp,
  "arrow-up-down": ArrowUpDown,
  "book-open": BookOpen,
  calendar: Calendar,
  camera: Camera,
  check: Check,
  "check-circle": CheckCircle2,
  "chevron-down": ChevronDown,
  "chevron-left": ChevronLeft,
  "chevron-right": ChevronRight,
  "chevron-up": ChevronUp,
  "clipboard-list": ClipboardList,
  clock: Clock,
  copy: Copy,
  download: Download,
  edit: FilePenLine,
  "external-link": ExternalLink,
  eye: Eye,
  "file-signature": FileSignature,
  "file-text": FileText,
  "flask-conical": FlaskConical,
  folder: Folder,
  lock: Lock,
  mail: Mail,
  "message-square": MessageSquare,
  mic: Mic,
  pause: Pause,
  phone: Phone,
  play: Play,
  plus: Plus,
  refresh: RefreshCw,
  "rotate-ccw": RotateCcw,
  "shield-check": ShieldCheck,
  sparkles: Sparkles,
  stethoscope: Stethoscope,
  ticket: Ticket,
  trash: Trash2,
  "trending-up": TrendingUp,
  unlock: Unlock,
  upload: Upload,
  users: Users,
  video: Video,
  wallet: Wallet,
  "x-circle": XCircle,
};
