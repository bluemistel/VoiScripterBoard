/* VoiScripterBoard 用の libmypaint config.h（glib・gettext・i18n を使わない Windows ビルド） */
#ifndef VSB_LIBMYPAINT_CONFIG_H
#define VSB_LIBMYPAINT_CONFIG_H

#define MYPAINT_CONFIG_USE_GLIB 0

#define HAVE_STDINT_H 1
#define HAVE_STDLIB_H 1
#define HAVE_STRING_H 1
#define HAVE_INTTYPES_H 1
#define STDC_HEADERS 1

#define GETTEXT_PACKAGE "libmypaint"
#define PACKAGE_NAME "libmypaint"
#define PACKAGE_STRING "libmypaint 1.6.1"
#define PACKAGE_TARNAME "libmypaint"
#define PACKAGE_VERSION "1.6.1"
#define PACKAGE_URL "https://github.com/mypaint/libmypaint"
#define PACKAGE_BUGREPORT "https://github.com/mypaint/libmypaint/issues"

#endif
