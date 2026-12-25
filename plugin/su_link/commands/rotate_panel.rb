require_relative 'base'

module SketchupLink
  module Commands
    # Rotates a panel in place around its center along one of the parent container's
    # principal axes (x, y or z) by angle_deg (90 degrees by default).
    class RotatePanel < Base
      def execute(request)
        require_keys_with_optional(request, %w[command id axis session_token], %w[angle_deg])
        authenticate(request)

        axis = request['axis']
        unless axis.is_a?(String) && Panel::ROTATION_AXES.key?(axis.downcase)
          raise ArgumentError, "axis must be 'x', 'y' or 'z'."
        end

        angle_deg = request.fetch('angle_deg', 90)
        validate_number!(angle_deg, 'angle_deg')
        raise ArgumentError, 'angle_deg must not be 0.' if angle_deg == 0

        object = SketchupLink.object_registry.get(request['id'])
        raise ArgumentError, "Object #{request['id']} is not a Panel." unless object.is_a?(Panel)

        object.rotate(axis, angle_deg)
        SyncQueue.changed(object.id)
        response('rotate_panel', object: object.to_h)
      end
    end
  end
end
